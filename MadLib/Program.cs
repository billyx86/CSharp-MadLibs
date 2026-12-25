using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MadLib
{
    // A single blank in a story: the prompt to ask the player and the
    // name of the word it collects. The name is written into the story
    // template as {name}, and the same name may be used on several lines
    // (e.g. the animal and verb in "The Hungry Fox" each appear twice).
    internal class Slot
    {
        public string Prompt;   // what to ask for
        public string Name;     // placeholder token used in the template, e.g. "adjective"
        public string Word;     // the word the player entered (filled in while playing)

        public Slot(string prompt, string name)
        {
            Prompt = prompt;
            Name = name;
        }
    }

    // A story is now pure data (issue #17): a title, the slots to fill,
    // and the template lines that turn those words into the finished
    // story. Each template line uses {slot name} placeholders; printing
    // the story just swaps every {name} for the word the player typed.
    internal class Story
    {
        public string Title;
        public Slot[] Slots;
        public string[] Lines;

        public Story(string title, Slot[] slots, string[] lines)
        {
            Title = title;
            Slots = slots;
            Lines = lines;

            string error = CheckSlots(Title, Slots, Lines);
            if (error != null)
            {
                throw new InvalidOperationException(error);
            }
        }

        // Returns every {token} in lines that does not match any slot name
        // (empty array when every placeholder is valid). Kept as a pure
        // static helper so unit tests can check templates without exiting
        // the process (issue #28).
        internal static string[] FindUnknownTokens(Slot[] slots, string[] lines)
        {
            string[] unknown = new string[0];
            foreach (string line in lines)
            {
                MatchCollection tokens = Regex.Matches(line, @"\{([A-Za-z]+)\}");
                foreach (Match token in tokens)
                {
                    string name = token.Groups[1].Value;
                    if (!HasSlot(slots, name))
                    {
                        Array.Resize(ref unknown, unknown.Length + 1);
                        unknown[unknown.Length - 1] = name;
                    }
                }
            }
            return unknown;
        }

        // Every {token} in the template must name a slot of this story,
        // so a typo'd placeholder (issue #20) fails loudly at startup
        // instead of printing the raw {token} in the finished story.
        // Returns null when every token is valid, or an error message
        // naming the bad token and the story it belongs to.
        internal static string CheckSlots(string title, Slot[] slots, string[] lines)
        {
            string[] unknown = FindUnknownTokens(slots, lines);
            if (unknown.Length == 0)
            {
                return null;
            }
            return "Story \"" + title + "\" uses unknown token {" +
                unknown[0] + "}. Fix the template or add a matching slot.";
        }

        private static bool HasSlot(Slot[] slots, string name)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Name == name)
                {
                    return true;
                }
            }
            return false;
        }

        // Ask for every slot's word, then print the finished story.
        public void Play()
        {
            for (int i = 0; i < Slots.Length; i++)
            {
                Slots[i].Word = Program.ReadWord(Slots[i].Prompt);
            }

            Console.WriteLine();                       // Blank line before the story.
            for (int i = 0; i < Lines.Length; i++)
            {
                Console.WriteLine(Fill(Lines[i]));     // Swap each {name} for its word.
            }
        }

        // Replace every {slot name} in a line with that slot's word.
        //
        // The replacement runs in a single pass over the template, so a
        // word the player typed is never scanned again. Sequential
        // String.Replace calls did rescan the already-filled text, and a
        // word that contained another slot's token was rewritten by the
        // later replacement (issue #23).
        internal string Fill(string line)
        {
            return Regex.Replace(line, "\\{([A-Za-z]+)\\}", delegate(Match match)
            {
                string name = match.Groups[1].Value;
                for (int i = 0; i < Slots.Length; i++)
                {
                    if (Slots[i].Name == name)
                    {
                        return Slots[i].Word;
                    }
                }
                return match.Value;   // Not a slot of this story: keep it verbatim.
            });
        }
    }

    // Loads and validates an external stories.json pack placed next to the
    // executable (issue #32). If the file is missing, callers fall back to the
    // embedded default stories in Program.GetStories(). If the file exists but
    // cannot be read, parsed, or validated, this fails loudly with an
    // InvalidOperationException instead of returning a half-built pack.
    internal static class StoryFile
    {
        public const string FileName = "stories.json";

        public static Story[] Load(string baseDirectory, out bool loadedFromFile)
        {
            string path = string.IsNullOrEmpty(baseDirectory)
                ? FileName
                : Path.Combine(baseDirectory, FileName);

            if (!File.Exists(path))
            {
                loadedFromFile = false;
                return Program.GetStories();
            }

            string json;
            try
            {
                json = File.ReadAllText(path);
            }
            catch (IOException ex)
            {
                throw new InvalidOperationException(
                    "Could not read " + FileName + ": " + ex.Message, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new InvalidOperationException(
                    "Could not read " + FileName + ": " + ex.Message, ex);
            }

            Story[] stories = Parse(json);
            loadedFromFile = true;
            return stories;
        }

        public static Story[] Parse(string json)
        {
            if (json == null)
            {
                throw new InvalidOperationException(
                    "Failed to parse " + FileName + ": content was null.");
            }

            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException(
                    "Failed to parse " + FileName + ": " + ex.Message, ex);
            }

            using (doc)
            {
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidOperationException(
                        FileName + " must contain a top-level JSON object with a \"stories\" array.");
                }

                JsonElement storiesElement;
                if (!root.TryGetProperty("stories", out storiesElement)
                    || storiesElement.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidOperationException(
                        FileName + " must contain a top-level \"stories\" array.");
                }

                int storyCount = storiesElement.GetArrayLength();
                if (storyCount == 0)
                {
                    throw new InvalidOperationException(
                        FileName + " must contain at least one story.");
                }

                Story[] stories = new Story[storyCount];
                for (int i = 0; i < storyCount; i++)
                {
                    stories[i] = ParseStory(storiesElement[i], i + 1);
                }
                return stories;
            }
        }

        private static Story ParseStory(JsonElement element, int storyNumber)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException(
                    "Story #" + storyNumber + " in " + FileName + " must be a JSON object.");
            }

            JsonElement titleElement;
            if (!element.TryGetProperty("title", out titleElement)
                || titleElement.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(titleElement.GetString()))
            {
                throw new InvalidOperationException(
                    "Story #" + storyNumber + " in " + FileName + " must have a non-empty \"title\".");
            }
            string title = titleElement.GetString();

            JsonElement slotsElement;
            if (!element.TryGetProperty("slots", out slotsElement)
                || slotsElement.ValueKind != JsonValueKind.Array
                || slotsElement.GetArrayLength() == 0)
            {
                throw new InvalidOperationException(
                    "Story \"" + title + "\" must have a non-empty \"slots\" array.");
            }

            int slotCount = slotsElement.GetArrayLength();
            Slot[] slots = new Slot[slotCount];
            for (int i = 0; i < slotCount; i++)
            {
                JsonElement slotElement = slotsElement[i];
                if (slotElement.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidOperationException(
                        "Story \"" + title + "\" slot #" + (i + 1) + " must be a JSON object.");
                }

                JsonElement promptElement;
                if (!slotElement.TryGetProperty("prompt", out promptElement)
                    || promptElement.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(promptElement.GetString()))
                {
                    throw new InvalidOperationException(
                        "Story \"" + title + "\" slot #" + (i + 1) + " must have a non-empty \"prompt\".");
                }

                JsonElement nameElement;
                if (!slotElement.TryGetProperty("name", out nameElement)
                    || nameElement.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(nameElement.GetString()))
                {
                    throw new InvalidOperationException(
                        "Story \"" + title + "\" slot #" + (i + 1) + " must have a non-empty \"name\".");
                }

                string name = nameElement.GetString();
                if (!Regex.IsMatch(name, "^[A-Za-z]+$"))
                {
                    throw new InvalidOperationException(
                        "Story \"" + title + "\" has invalid slot name \"" + name
                        + "\" (slot names must contain letters A-Z only).");
                }

                for (int k = 0; k < i; k++)
                {
                    if (slots[k].Name == name)
                    {
                        throw new InvalidOperationException(
                            "Story \"" + title + "\" has duplicate slot name \"" + name + "\".");
                    }
                }

                slots[i] = new Slot(promptElement.GetString(), name);
            }

            JsonElement linesElement;
            if (!element.TryGetProperty("lines", out linesElement)
                || linesElement.ValueKind != JsonValueKind.Array
                || linesElement.GetArrayLength() == 0)
            {
                throw new InvalidOperationException(
                    "Story \"" + title + "\" must have a non-empty \"lines\" array.");
            }

            int lineCount = linesElement.GetArrayLength();
            string[] lines = new string[lineCount];
            for (int i = 0; i < lineCount; i++)
            {
                JsonElement lineElement = linesElement[i];
                if (lineElement.ValueKind != JsonValueKind.String)
                {
                    throw new InvalidOperationException(
                        "Story \"" + title + "\" line #" + (i + 1) + " must be a string.");
                }
                lines[i] = lineElement.GetString();
            }

            return new Story(title, slots, lines);
        }
    }

    internal class Program
    {
        // The stories, as data (issue #16, #17). Adding a story is now just
        // adding another entry to this array - no changes to the game loop.
        internal static Story[] GetStories()
        {
            return new Story[]
            {
                new Story(
                    "Roses",
                    new Slot[]
                    {
                        new Slot("Enter a colour: ", "colour"),
                        new Slot("Enter a plural noun: ", "pluralNoun"),
                        new Slot("Enter a thing: ", "thing"),
                        new Slot("Enter an adjective: ", "adjective"),
                        new Slot("Enter an animal: ", "animal"),
                        new Slot("Enter an adverb: ", "adverb"),
                        new Slot("Enter a noun: ", "noun"),
                    },
                    new string[]
                    {
                        "Roses are {colour}",
                        "{pluralNoun} are blue",
                        "I love {thing}",
                        "Just like {adjective} {animal}",
                        "dancing {adverb} under the {noun}",
                    }),

                new Story(
                    "The Hungry Fox",
                    new Slot[]
                    {
                        new Slot("Enter an adjective: ", "adjective"),
                        new Slot("Enter an animal: ", "animal"),
                        new Slot("Enter a place: ", "place"),
                        new Slot("Enter a food: ", "food"),
                        new Slot("Enter a verb: ", "verb"),
                    },
                    new string[]
                    {
                        "Last night, a {adjective} {animal}",
                        "sneaked into my {place}",
                        "and ate all of my {food}.",
                        "\"Get out!\" I {verb}.",
                        "But the {animal} just {verb}",   // The same word can be used more than once.
                        "and disappeared into the night.",
                    }),

                new Story(
                    "The Grumpy Dragon",
                    new Slot[]
                    {
                        new Slot("Enter an adjective: ", "adjective"),
                        new Slot("Enter a creature: ", "creature"),
                        new Slot("Enter a place: ", "place"),
                        new Slot("Enter a food: ", "food"),
                        new Slot("Enter an exclamation: ", "exclamation"),
                    },
                    new string[]
                    {
                        "Long ago, a {adjective} {creature}",
                        "lived in the {place}.",
                        "It was always grumpy about its {food}.",
                        "\"{exclamation}!\" it roared.",
                        "and it grumbled back into the {place}.",   // The same word can be used more than once.
                    }),
            };
        }

        // Loads stories from stories.json in baseDirectory when present, or
        // falls back to the embedded default stories from GetStories() (issue #32).
        internal static Story[] LoadStories(string baseDirectory)
        {
            bool loadedFromFile;
            return LoadStories(baseDirectory, out loadedFromFile);
        }

        internal static Story[] LoadStories(string baseDirectory, out bool loadedFromFile)
        {
            return StoryFile.Load(baseDirectory, out loadedFromFile);
        }

        // Reads one word of input for the game.
        //
        // The differences from a plain Console.ReadLine() are:
        //   * A null result means there is no more input to read (end of
        //     file), which happens when the program is run from a pipe and the
        //     input runs out. Instead of formatting an empty story, it says
        //     goodbye and stops, so the user always gets a message.
        //   * An empty or whitespace-only line is not a word, so it re-asks
        //     with the same prompt instead of formatting a broken story line
        //     like "Roses are" with nothing after it (issue #11).
        internal static string ReadWord(string prompt)
        {
            while (true)
            {
                Console.WriteLine(prompt);
                string word = Console.ReadLine();
                if (word == null)                                   // No more input (end of file), e.g. running from a pipe.
                {
                    Console.WriteLine("No more input - goodbye.");   // Friendly message instead of an empty story.
                    Environment.Exit(0);                             // End the program cleanly.
                }
                if (word.Trim().Length > 0)                          // A real word - hand it back.
                {
                    return word.Trim();                               // Trimmed, so leading/trailing whitespace never reaches the story (issue #13).
                }
                Console.WriteLine("Please enter a word - it can't be empty."); // Blank line: ask again.
            }
        }

        // Accepts the play-again answer. Anything yes-like (trimmed,
        // case-insensitive, so "Y", " y " and "yes" all count) plays again;
        // everything else ends the game (issue #10).
        internal static bool IsYes(string answer)
        {
            if (answer == null)
            {
                return false;
            }
            string trimmed = answer.Trim().ToLowerInvariant();
            return trimmed == "y" || trimmed == "yes";
        }

        // Finds the story a choice refers to (issue #24): a number from 1
        // up to the story count (the canonical form), or a title, or a
        // prefix of one, case-insensitive and trimmed. Returns null when
        // nothing matches, or when a prefix fits more than one story ("the"
        // matches The Hungry Fox and The Grumpy Dragon) so nothing ever
        // starts by accident.
        internal static Story FindStory(Story[] stories, string choice)
        {
            if (choice == null)
            {
                return null;
            }
            string trimmed = choice.Trim();
            if (trimmed.Length == 0)
            {
                return null;
            }

            int number;
            if (int.TryParse(trimmed, out number)
                && number >= 1
                && number <= stories.Length)
            {
                return stories[number - 1];
            }

            // Not a number: the title, or the start of it, has to fit
            // exactly one story to count.
            string lower = trimmed.ToLowerInvariant();
            Story match = null;
            int matches = 0;
            for (int i = 0; i < stories.Length; i++)
            {
                if (stories[i].Title.ToLowerInvariant().StartsWith(lower))
                {
                    matches++;
                    match = stories[i];
                }
            }
            return matches == 1 ? match : null;
        }

        static void Main(string[] args)
        {
            Story[] stories;
            bool loadedFromFile;
            try
            {
                stories = LoadStories(AppContext.BaseDirectory, out loadedFromFile);
            }
            catch (InvalidOperationException ex)
            {
                Console.Error.WriteLine(ex.Message);
                Environment.Exit(1);
                return;
            }

            if (!loadedFromFile)
            {
                Console.WriteLine("stories.json not found — using the built-in default stories.");
            }

            while (true)
            {
                // Offer the stories and let the player pick one. The menu is
                // built from the data, so it grows automatically when a story
                // is added (issue #16).
                Console.WriteLine("Welcome to Mad Libs!");
                Console.WriteLine("Choose a story:");
                for (int i = 0; i < stories.Length; i++)
                {
                    Console.WriteLine("  " + (i + 1) + " - " + stories[i].Title);
                }
                string choice = ReadWord("Enter your choice (1-" + stories.Length + "): ");

                // A story number or a story title starts a story; anything
                // else gets an error and the prompt again, so a typo can't
                // start the wrong story silently (issue #9, #24).
                Story chosen = null;
                while (chosen == null)
                {
                    chosen = FindStory(stories, choice);
                    if (chosen == null)
                    {
                        // Built from the data like the menu prompt, so the
                        // range stays correct when a story is added
                        // (issue #19).
                        Console.WriteLine(
                            "Invalid choice - please enter 1-" + stories.Length
                            + " or a story title.");
                        choice = ReadWord("Enter your choice (1-" + stories.Length + "): ");
                    }
                }

                chosen.Play();

                Console.WriteLine();
                string playAgain = ReadWord("Play again? (y/n): ");
                if (!IsYes(playAgain))
                {
                    break;
                }
                Console.WriteLine();
            }
        }
    }
}
