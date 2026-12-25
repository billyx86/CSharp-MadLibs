using System;
using System.IO;
using System.Text.Json;
using MadLib;

namespace MadLib.Tests
{
    // Zero-dependency console test runner for Story and choice-selection logic
    // (issue #28). Prints a failure message to stderr and exits 1 on the first
    // failed assertion, or prints the total passed count and exits 0.
    internal class Program
    {
        private static int assertions = 0;

        static void Main(string[] args)
        {
            TestFillBasicAndRepeatedSlots();
            TestFillVerbatimSlotToken();
            TestCheckSlotsValidAndUnknownTokens();
            TestFindStoryByNumber();
            TestFindStoryByTitleAndPrefix();
            TestFindStoryTrimmedAndBlankInput();
            TestIsYes();
            TestLoadStoriesMissingFileFallback();
            TestLoadStoriesValidFixtureAndExtraKeys();
            TestLoadStoriesUnknownTokenFails();
            TestLoadStoriesDuplicateSlotNameFails();
            TestLoadStoriesInvalidFixturesAndMalformedJson();
            TestDefaultPackRoundTripsThroughJson();

            Console.WriteLine("All " + assertions + " assertions passed.");
        }

        // ---- Story.Fill tests -----------------------------------------------

        static void TestFillBasicAndRepeatedSlots()
        {
            Story story = new Story(
                "Sample",
                new Slot[]
                {
                    new Slot("Enter an animal: ", "animal"),
                    new Slot("Enter a verb: ", "verb"),
                },
                new string[]
                {
                    "The {animal} {verb}.",
                    "The {animal} {verb} again, {animal}!",
                    "No placeholders here.",
                    "Literal braces {} and {123} stay intact.",
                });

            story.Slots[0].Word = "fox";
            story.Slots[1].Word = "jumped";

            AssertEqual("The fox jumped.", story.Fill(story.Lines[0]), "Fill replaces multiple slots on one line");
            AssertEqual("The fox jumped again, fox!", story.Fill(story.Lines[1]), "Fill replaces repeated slot occurrences");
            AssertEqual("No placeholders here.", story.Fill(story.Lines[2]), "Fill leaves plain lines unchanged");
            AssertEqual("Literal braces {} and {123} stay intact.", story.Fill(story.Lines[3]), "Fill ignores non-letter braces");
        }

        // Regression test for issue #23: Fill must run in a single pass so a
        // player word that looks like another slot token is kept verbatim.
        static void TestFillVerbatimSlotToken()
        {
            // Adjective contains "{noun}", which must NOT be rewritten to "tree".
            Story story = new Story(
                "One Pass",
                new Slot[]
                {
                    new Slot("Enter an adjective: ", "adjective"),
                    new Slot("Enter a noun: ", "noun"),
                },
                new string[]
                {
                    "A {adjective} {noun}.",
                });

            story.Slots[0].Word = "{noun}";
            story.Slots[1].Word = "tree";

            AssertEqual(
                "A {noun} tree.",
                story.Fill(story.Lines[0]),
                "Fill keeps player word '{noun}' verbatim instead of rewriting it");

            // Mutual token swap: neither word should be rescanned into the other.
            Story swap = new Story(
                "Swap",
                new Slot[]
                {
                    new Slot("Enter first: ", "first"),
                    new Slot("Enter second: ", "second"),
                },
                new string[]
                {
                    "{first} / {second}",
                });

            swap.Slots[0].Word = "{second}";
            swap.Slots[1].Word = "{first}";

            AssertEqual(
                "{second} / {first}",
                swap.Fill(swap.Lines[0]),
                "Fill does not cross-substitute swapped token words");

            // Self-referential word stays verbatim without looping.
            swap.Slots[0].Word = "{first}";
            swap.Slots[1].Word = "plain";
            AssertEqual(
                "{first} / plain",
                swap.Fill(swap.Lines[0]),
                "Fill keeps self-referential token word verbatim");

            // Same scenario against the real Roses story template.
            Story roses = MadLib.Program.GetStories()[0];
            roses.Slots[0].Word = "{animal}";     // colour
            roses.Slots[1].Word = "dogs";         // pluralNoun
            roses.Slots[2].Word = "ice cream";    // thing
            roses.Slots[3].Word = "fluffy";       // adjective
            roses.Slots[4].Word = "cat";          // animal
            roses.Slots[5].Word = "gracefully";   // adverb
            roses.Slots[6].Word = "tree";         // noun

            AssertEqual(
                "Roses are {animal}",
                roses.Fill(roses.Lines[0]),
                "Roses keeps '{animal}' typed for colour verbatim");
            AssertEqual(
                "Just like fluffy cat",
                roses.Fill(roses.Lines[3]),
                "Roses still substitutes the real {animal} slot normally");
        }

        // ---- Story.CheckSlots / FindUnknownTokens tests ---------------------

        // Regression test for issue #20: unknown {token} placeholders must be
        // detected and reported with both the story title and the bad token.
        static void TestCheckSlotsValidAndUnknownTokens()
        {
            // Every built-in story must validate cleanly.
            Story[] builtIn = MadLib.Program.GetStories();
            AssertEqual(3, builtIn.Length, "GetStories returns all three built-in stories");
            for (int i = 0; i < builtIn.Length; i++)
            {
                string[] unknown = Story.FindUnknownTokens(builtIn[i].Slots, builtIn[i].Lines);
                AssertEqual(0, unknown.Length, "Built-in story \"" + builtIn[i].Title + "\" has no unknown tokens");
                AssertNull(
                    Story.CheckSlots(builtIn[i].Title, builtIn[i].Slots, builtIn[i].Lines),
                    "CheckSlots returns null for built-in story \"" + builtIn[i].Title + "\"");
            }

            // A single typo'd token (mirroring the #20 smoke test).
            Slot[] slots = new Slot[]
            {
                new Slot("Enter an exclamation: ", "exclamation"),
            };
            string[] badLines = new string[]
            {
                "\"{exclamtion}!\" it roared.",
            };

            string[] found = Story.FindUnknownTokens(slots, badLines);
            AssertEqual(1, found.Length, "FindUnknownTokens detects one unknown token");
            AssertEqual("exclamtion", found[0], "FindUnknownTokens reports the exact unknown token name");

            string error = Story.CheckSlots("The Grumpy Dragon", slots, badLines);
            AssertNotNull(error, "CheckSlots returns an error message for an unknown token");
            AssertContains(error, "The Grumpy Dragon", "CheckSlots error names the story");
            AssertContains(error, "{exclamtion}", "CheckSlots error names the unknown token");

            // Multiple unknown tokens across multiple lines.
            string[] multiBadLines = new string[]
            {
                "Valid {exclamation} and bad {mystery}.",
                "Another bad {typo} here.",
            };
            string[] multiFound = Story.FindUnknownTokens(slots, multiBadLines);
            AssertEqual(2, multiFound.Length, "FindUnknownTokens collects every unknown token");
            AssertEqual("mystery", multiFound[0], "First unknown token is reported first");
            AssertEqual("typo", multiFound[1], "Second unknown token is reported second");

            string multiError = Story.CheckSlots("Multi Bad", slots, multiBadLines);
            AssertContains(multiError, "Multi Bad", "CheckSlots names the story on multiple unknown tokens");
            AssertContains(multiError, "{mystery}", "CheckSlots names the first unknown token");

            // Constructing a Story with an unknown token throws loudly without
            // terminating the test runner process.
            bool threw = false;
            string exceptionMessage = null;
            try
            {
                new Story("Broken Story", slots, badLines);
            }
            catch (InvalidOperationException ex)
            {
                threw = true;
                exceptionMessage = ex.Message;
            }
            AssertTrue(threw, "Story constructor throws InvalidOperationException on unknown token");
            AssertContains(exceptionMessage, "Broken Story", "Story constructor error names the story");
            AssertContains(exceptionMessage, "{exclamtion}", "Story constructor error names the unknown token");
        }

        // ---- Program.FindStory tests ----------------------------------------

        static void TestFindStoryByNumber()
        {
            Story[] stories = MadLib.Program.GetStories();

            Story s1 = MadLib.Program.FindStory(stories, "1");
            AssertNotNull(s1, "Choice '1' resolves to a story");
            AssertEqual("Roses", s1.Title, "Choice '1' selects Roses");

            Story s2 = MadLib.Program.FindStory(stories, "2");
            AssertNotNull(s2, "Choice '2' resolves to a story");
            AssertEqual("The Hungry Fox", s2.Title, "Choice '2' selects The Hungry Fox");

            Story s3 = MadLib.Program.FindStory(stories, "3");
            AssertNotNull(s3, "Choice '3' resolves to a story");
            AssertEqual("The Grumpy Dragon", s3.Title, "Choice '3' selects The Grumpy Dragon");

            // Out-of-range numbers must be rejected.
            AssertNull(MadLib.Program.FindStory(stories, "0"), "Choice '0' is out of range");
            AssertNull(MadLib.Program.FindStory(stories, "-1"), "Negative choice '-1' is out of range");
            AssertNull(MadLib.Program.FindStory(stories, "4"), "Choice '4' is out of range");
            AssertNull(MadLib.Program.FindStory(stories, "99"), "Choice '99' is out of range");
        }

        static void TestFindStoryByTitleAndPrefix()
        {
            Story[] stories = MadLib.Program.GetStories();

            // Exact titles, case-insensitive.
            AssertEqual("Roses", MadLib.Program.FindStory(stories, "Roses").Title, "Exact title 'Roses' matches");
            AssertEqual("Roses", MadLib.Program.FindStory(stories, "roses").Title, "Lowercase title 'roses' matches");
            AssertEqual("Roses", MadLib.Program.FindStory(stories, "ROSES").Title, "Uppercase title 'ROSES' matches");
            AssertEqual("The Hungry Fox", MadLib.Program.FindStory(stories, "the hungry fox").Title, "Case-insensitive exact title 'the hungry fox' matches");
            AssertEqual("The Grumpy Dragon", MadLib.Program.FindStory(stories, "THE GRUMPY DRAGON").Title, "Case-insensitive exact title 'THE GRUMPY DRAGON' matches");

            // Unique prefixes, case-insensitive.
            AssertEqual("Roses", MadLib.Program.FindStory(stories, "r").Title, "Unique prefix 'r' selects Roses");
            AssertEqual("Roses", MadLib.Program.FindStory(stories, "Ros").Title, "Unique prefix 'Ros' selects Roses");
            AssertEqual("The Hungry Fox", MadLib.Program.FindStory(stories, "The Hungry").Title, "Unique prefix 'The Hungry' selects The Hungry Fox");
            AssertEqual("The Hungry Fox", MadLib.Program.FindStory(stories, "the h").Title, "Unique lowercase prefix 'the h' selects The Hungry Fox");
            AssertEqual("The Grumpy Dragon", MadLib.Program.FindStory(stories, "THE GRUMPY").Title, "Unique uppercase prefix 'THE GRUMPY' selects The Grumpy Dragon");
            AssertEqual("The Grumpy Dragon", MadLib.Program.FindStory(stories, "the g").Title, "Unique lowercase prefix 'the g' selects The Grumpy Dragon");

            // Ambiguous prefixes match more than one story and must be rejected.
            AssertNull(MadLib.Program.FindStory(stories, "the"), "Ambiguous prefix 'the' is rejected");
            AssertNull(MadLib.Program.FindStory(stories, "THE"), "Ambiguous uppercase prefix 'THE' is rejected");
            AssertNull(MadLib.Program.FindStory(stories, "The "), "Ambiguous prefix 'The ' is rejected");

            // Non-matching strings and mid-title substrings must be rejected.
            AssertNull(MadLib.Program.FindStory(stories, "zzz"), "Unknown text 'zzz' is rejected");
            AssertNull(MadLib.Program.FindStory(stories, "fox"), "Mid-title substring 'fox' is rejected");
            AssertNull(MadLib.Program.FindStory(stories, "dragon"), "Mid-title substring 'dragon' is rejected");
        }

        static void TestFindStoryTrimmedAndBlankInput()
        {
            Story[] stories = MadLib.Program.GetStories();

            // Leading and trailing whitespace around numbers.
            AssertEqual("Roses", MadLib.Program.FindStory(stories, "  1  ").Title, "Trimmed numeric choice '  1  ' selects Roses");
            AssertEqual("The Hungry Fox", MadLib.Program.FindStory(stories, "\t2\t").Title, "Tab-padded numeric choice selects The Hungry Fox");
            AssertEqual("The Grumpy Dragon", MadLib.Program.FindStory(stories, " 3 ").Title, "Space-padded numeric choice ' 3 ' selects The Grumpy Dragon");

            // Leading and trailing whitespace around titles and prefixes.
            AssertEqual("Roses", MadLib.Program.FindStory(stories, "  roses  ").Title, "Trimmed title '  roses  ' selects Roses");
            AssertEqual("The Hungry Fox", MadLib.Program.FindStory(stories, "  The Hungry  ").Title, "Trimmed prefix '  The Hungry  ' selects The Hungry Fox");
            AssertEqual("The Grumpy Dragon", MadLib.Program.FindStory(stories, "\tTHE GRUMPY\t").Title, "Trimmed prefix 'THE GRUMPY' selects The Grumpy Dragon");

            // Trimmed ambiguous prefix is still rejected.
            AssertNull(MadLib.Program.FindStory(stories, "  the  "), "Trimmed ambiguous prefix '  the  ' is rejected");

            // Empty, whitespace-only, and null choices are rejected even when
            // there is only a single story in the list.
            AssertNull(MadLib.Program.FindStory(stories, ""), "Empty choice is rejected");
            AssertNull(MadLib.Program.FindStory(stories, "   "), "Whitespace-only choice is rejected");
            AssertNull(MadLib.Program.FindStory(stories, null), "Null choice is rejected");

            Story[] singleStory = new Story[] { stories[0] };
            AssertNull(MadLib.Program.FindStory(singleStory, ""), "Empty choice is rejected even for a single-story list");
            AssertNull(MadLib.Program.FindStory(singleStory, "   "), "Whitespace-only choice is rejected even for a single-story list");
        }

        // ---- Program.IsYes tests --------------------------------------------

        static void TestIsYes()
        {
            AssertTrue(MadLib.Program.IsYes("y"), "IsYes accepts 'y'");
            AssertTrue(MadLib.Program.IsYes("Y"), "IsYes accepts 'Y'");
            AssertTrue(MadLib.Program.IsYes("yes"), "IsYes accepts 'yes'");
            AssertTrue(MadLib.Program.IsYes("YES"), "IsYes accepts 'YES'");
            AssertTrue(MadLib.Program.IsYes(" y "), "IsYes trims ' y '");
            AssertTrue(MadLib.Program.IsYes("  Yes  "), "IsYes trims '  Yes  '");

            AssertFalse(MadLib.Program.IsYes("n"), "IsYes rejects 'n'");
            AssertFalse(MadLib.Program.IsYes("N"), "IsYes rejects 'N'");
            AssertFalse(MadLib.Program.IsYes("no"), "IsYes rejects 'no'");
            AssertFalse(MadLib.Program.IsYes(""), "IsYes rejects empty string");
            AssertFalse(MadLib.Program.IsYes("   "), "IsYes rejects whitespace");
            AssertFalse(MadLib.Program.IsYes(null), "IsYes rejects null");
        }

        // ---- Program.LoadStories / stories.json tests (issue #32) -----------

        static void TestLoadStoriesMissingFileFallback()
        {
            WithTempDir(delegate(string dir)
            {
                bool loadedFromFile;
                Story[] stories = MadLib.Program.LoadStories(dir, out loadedFromFile);
                Story[] builtIn = MadLib.Program.GetStories();

                AssertFalse(loadedFromFile, "Missing stories.json reports loadedFromFile=false");
                AssertEqual(builtIn.Length, stories.Length, "Missing stories.json falls back to all 3 built-in stories");
                for (int i = 0; i < builtIn.Length; i++)
                {
                    AssertEqual(
                        builtIn[i].Title,
                        stories[i].Title,
                        "Fallback story #" + (i + 1) + " title matches GetStories()");
                }

                // Single-argument overload behaves identically.
                Story[] singleArg = MadLib.Program.LoadStories(dir);
                AssertEqual(builtIn.Length, singleArg.Length, "LoadStories(dir) returns built-in stories when file is missing");
            });
        }

        static void TestLoadStoriesValidFixtureAndExtraKeys()
        {
            WithTempDir(delegate(string dir)
            {
                string json = @"{
  ""schemaVersion"": 1,
  ""stories"": [
    {
      ""title"": ""Space Picnic"",
      ""author"": ""ignored-extra-key"",
      ""slots"": [
        { ""prompt"": ""Enter an adjective: "", ""name"": ""adjective"", ""hint"": ""ignored"" },
        { ""prompt"": ""Enter a planet: "", ""name"": ""planet"" }
      ],
      ""lines"": [
        ""We packed a {adjective} lunch"",
        ""and flew to {planet}.""
      ]
    }
  ]
}";
                File.WriteAllText(Path.Combine(dir, StoryFile.FileName), json);

                bool loadedFromFile;
                Story[] stories = MadLib.Program.LoadStories(dir, out loadedFromFile);

                AssertTrue(loadedFromFile, "Valid stories.json reports loadedFromFile=true");
                AssertEqual(1, stories.Length, "Valid stories.json loads the single custom story");
                AssertEqual("Space Picnic", stories[0].Title, "Loaded story title matches fixture");
                AssertEqual(2, stories[0].Slots.Length, "Loaded story slot count matches fixture");
                AssertEqual("Enter an adjective: ", stories[0].Slots[0].Prompt, "First slot prompt matches fixture");
                AssertEqual("adjective", stories[0].Slots[0].Name, "First slot name matches fixture");
                AssertEqual("Enter a planet: ", stories[0].Slots[1].Prompt, "Second slot prompt matches fixture");
                AssertEqual("planet", stories[0].Slots[1].Name, "Second slot name matches fixture");
                AssertEqual(2, stories[0].Lines.Length, "Loaded story line count matches fixture");
                AssertEqual("We packed a {adjective} lunch", stories[0].Lines[0], "First line matches fixture");
                AssertEqual("and flew to {planet}.", stories[0].Lines[1], "Second line matches fixture");

                stories[0].Slots[0].Word = "cosmic";
                stories[0].Slots[1].Word = "Mars";
                AssertEqual("We packed a cosmic lunch", stories[0].Fill(stories[0].Lines[0]), "Loaded story fills line 1");
                AssertEqual("and flew to Mars.", stories[0].Fill(stories[0].Lines[1]), "Loaded story fills line 2");
            });
        }

        static void TestLoadStoriesUnknownTokenFails()
        {
            WithTempDir(delegate(string dir)
            {
                string json = @"{
  ""stories"": [
    {
      ""title"": ""Broken Rocket"",
      ""slots"": [
        { ""prompt"": ""Enter a noun: "", ""name"": ""noun"" }
      ],
      ""lines"": [
        ""Launch the {noun} toward {galxy}!""
      ]
    }
  ]
}";
                File.WriteAllText(Path.Combine(dir, StoryFile.FileName), json);

                string message = AssertFails(
                    delegate { MadLib.Program.LoadStories(dir); },
                    "LoadStories throws on unknown template token");
                AssertContains(message, "Broken Rocket", "Unknown token error names the story");
                AssertContains(message, "{galxy}", "Unknown token error names the bad token");
            });
        }

        static void TestLoadStoriesDuplicateSlotNameFails()
        {
            WithTempDir(delegate(string dir)
            {
                string json = @"{
  ""stories"": [
    {
      ""title"": ""Double Trouble"",
      ""slots"": [
        { ""prompt"": ""Enter a noun: "", ""name"": ""noun"" },
        { ""prompt"": ""Enter another noun: "", ""name"": ""noun"" }
      ],
      ""lines"": [
        ""A {noun} met a {noun}.""
      ]
    }
  ]
}";
                File.WriteAllText(Path.Combine(dir, StoryFile.FileName), json);

                string message = AssertFails(
                    delegate { MadLib.Program.LoadStories(dir); },
                    "LoadStories throws on duplicate slot name");
                AssertContains(message, "Double Trouble", "Duplicate slot error names the story");
                AssertContains(message, "noun", "Duplicate slot error names the duplicated slot");
            });
        }

        static void TestLoadStoriesInvalidFixturesAndMalformedJson()
        {
            string[] badCases = new string[]
            {
                // Malformed JSON
                "{ not valid json",
                // Wrong top-level shape (array instead of object)
                "[]",
                // Missing top-level stories array
                "{ \"other\": [] }",
                // Empty stories array
                "{ \"stories\": [] }",
                // Empty title
                "{ \"stories\": [ { \"title\": \"\", \"slots\": [ { \"prompt\": \"P: \", \"name\": \"word\" } ], \"lines\": [ \"{word}\" ] } ] }",
                // Missing title
                "{ \"stories\": [ { \"slots\": [ { \"prompt\": \"P: \", \"name\": \"word\" } ], \"lines\": [ \"{word}\" ] } ] }",
                // Empty slots list
                "{ \"stories\": [ { \"title\": \"No Slots\", \"slots\": [], \"lines\": [ \"Hello\" ] } ] }",
                // Empty lines list
                "{ \"stories\": [ { \"title\": \"No Lines\", \"slots\": [ { \"prompt\": \"P: \", \"name\": \"word\" } ], \"lines\": [] } ] }",
                // Empty slot prompt
                "{ \"stories\": [ { \"title\": \"Empty Prompt\", \"slots\": [ { \"prompt\": \"  \", \"name\": \"word\" } ], \"lines\": [ \"{word}\" ] } ] }",
                // Empty slot name
                "{ \"stories\": [ { \"title\": \"Empty Name\", \"slots\": [ { \"prompt\": \"P: \", \"name\": \"\" } ], \"lines\": [ \"Hello\" ] } ] }",
                // Non-letter slot name (violates {[A-Za-z]+})
                "{ \"stories\": [ { \"title\": \"Bad Slot Name\", \"slots\": [ { \"prompt\": \"P: \", \"name\": \"bad_name1\" } ], \"lines\": [ \"Hello\" ] } ] }",
            };

            string[] labels = new string[]
            {
                "Malformed JSON throws",
                "Non-object top-level JSON throws",
                "Missing stories array throws",
                "Empty stories array throws",
                "Empty story title throws",
                "Missing story title throws",
                "Empty slots array throws",
                "Empty lines array throws",
                "Empty slot prompt throws",
                "Empty slot name throws",
                "Non-letter slot name throws",
            };

            for (int i = 0; i < badCases.Length; i++)
            {
                string payload = badCases[i];
                string label = labels[i];
                WithTempDir(delegate(string dir)
                {
                    File.WriteAllText(Path.Combine(dir, StoryFile.FileName), payload);
                    AssertFails(delegate { MadLib.Program.LoadStories(dir); }, label);
                });
            }
        }

        // Drift guard: serializing the embedded GetStories() pack as JSON and
        // loading it back through LoadStories() must preserve every story's
        // title, slots, and lines identically.
        static void TestDefaultPackRoundTripsThroughJson()
        {
            Story[] builtIn = MadLib.Program.GetStories();

            string json;
            using (MemoryStream stream = new MemoryStream())
            {
                using (Utf8JsonWriter writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    writer.WritePropertyName("stories");
                    writer.WriteStartArray();
                    for (int i = 0; i < builtIn.Length; i++)
                    {
                        writer.WriteStartObject();
                        writer.WriteString("title", builtIn[i].Title);

                        writer.WritePropertyName("slots");
                        writer.WriteStartArray();
                        for (int s = 0; s < builtIn[i].Slots.Length; s++)
                        {
                            writer.WriteStartObject();
                            writer.WriteString("prompt", builtIn[i].Slots[s].Prompt);
                            writer.WriteString("name", builtIn[i].Slots[s].Name);
                            writer.WriteEndObject();
                        }
                        writer.WriteEndArray();

                        writer.WritePropertyName("lines");
                        writer.WriteStartArray();
                        for (int l = 0; l < builtIn[i].Lines.Length; l++)
                        {
                            writer.WriteStringValue(builtIn[i].Lines[l]);
                        }
                        writer.WriteEndArray();

                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                json = System.Text.Encoding.UTF8.GetString(stream.ToArray());
            }

            WithTempDir(delegate(string dir)
            {
                File.WriteAllText(Path.Combine(dir, StoryFile.FileName), json);

                bool loadedFromFile;
                Story[] roundTripped = MadLib.Program.LoadStories(dir, out loadedFromFile);

                AssertTrue(loadedFromFile, "Round-trip default pack loads from stories.json");
                AssertEqual(builtIn.Length, roundTripped.Length, "Round-trip preserves story count");
                for (int i = 0; i < builtIn.Length; i++)
                {
                    AssertEqual(builtIn[i].Title, roundTripped[i].Title, "Round-trip preserves title for story #" + (i + 1));
                    AssertEqual(builtIn[i].Slots.Length, roundTripped[i].Slots.Length, "Round-trip preserves slot count for " + builtIn[i].Title);
                    AssertEqual(builtIn[i].Lines.Length, roundTripped[i].Lines.Length, "Round-trip preserves line count for " + builtIn[i].Title);
                    for (int s = 0; s < builtIn[i].Slots.Length; s++)
                    {
                        AssertEqual(builtIn[i].Slots[s].Prompt, roundTripped[i].Slots[s].Prompt, "Round-trip preserves slot prompt in " + builtIn[i].Title);
                        AssertEqual(builtIn[i].Slots[s].Name, roundTripped[i].Slots[s].Name, "Round-trip preserves slot name in " + builtIn[i].Title);
                    }
                    for (int l = 0; l < builtIn[i].Lines.Length; l++)
                    {
                        AssertEqual(builtIn[i].Lines[l], roundTripped[i].Lines[l], "Round-trip preserves line in " + builtIn[i].Title);
                    }
                }
            });
        }

        static void WithTempDir(Action<string> action)
        {
            string dir = Path.Combine(Path.GetTempPath(), "madlib-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                action(dir);
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
        }

        // ---- Assertion helpers (zero dependencies, exit 1 on first fail) ----

        static void AssertEqual(string expected, string actual, string label)
        {
            if (expected != actual)
            {
                Fail(label + ": expected \"" + expected + "\", got \"" + actual + "\"");
            }
            assertions++;
        }

        static void AssertEqual(int expected, int actual, string label)
        {
            if (expected != actual)
            {
                Fail(label + ": expected " + expected + ", got " + actual);
            }
            assertions++;
        }

        static void AssertTrue(bool condition, string label)
        {
            if (!condition)
            {
                Fail(label + ": expected true, got false");
            }
            assertions++;
        }

        static void AssertFalse(bool condition, string label)
        {
            if (condition)
            {
                Fail(label + ": expected false, got true");
            }
            assertions++;
        }

        static void AssertNull(object value, string label)
        {
            if (value != null)
            {
                Fail(label + ": expected null, got \"" + value + "\"");
            }
            assertions++;
        }

        static void AssertNotNull(object value, string label)
        {
            if (value == null)
            {
                Fail(label + ": expected non-null value, got null");
            }
            assertions++;
        }

        static void AssertContains(string haystack, string needle, string label)
        {
            if (haystack == null || haystack.IndexOf(needle, StringComparison.Ordinal) < 0)
            {
                Fail(label + ": expected \"" + haystack + "\" to contain \"" + needle + "\"");
            }
            assertions++;
        }

        static string AssertFails(Action action, string label)
        {
            try
            {
                action();
            }
            catch (InvalidOperationException ex)
            {
                assertions++;
                return ex.Message;
            }
            Fail(label + ": expected InvalidOperationException, but nothing was thrown");
            return null;
        }

        static void Fail(string message)
        {
            Console.Error.WriteLine("FAIL: " + message);
            Environment.Exit(1);
        }
    }
}
