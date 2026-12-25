# CSharp-MadLibs

A basic [Mad Libs](https://en.wikipedia.org/wiki/Mad_Libs) game written in C#.
You pick a story, then type in a few words — a colour, a plural noun, an animal,
a verb, and so on — and the program fills them into a short, often funny, story.
There are three stories to choose from, each with its own set of slots.

It was written as a beginner exercise in C#, so it is a single file with
deliberately simple, heavily-commented code. The stories themselves are defined
as data (a title, a list of slots, and the template lines), so you can drop a
custom `stories.json` next to the executable (or fall back to the 3 built-in
stories in `GetStories()`) — the game loop does not change.

## Requirements

The project is multi-targeted: **net8.0** and **.NET Framework 4.7.2**
(the net472 reference assemblies are restored from NuGet, so building it
only takes the [.NET SDK](https://dotnet.microsoft.com/download) — no Mono
needed). On Windows you can also open the `.sln` in Visual Studio.

- Linux/Mac/Windows: the .NET SDK (8.0 or later)
- Windows: .NET Framework 4.7.2 (or Visual Studio) for the net472 target

## Building

With the .NET SDK, from the repository root:

```sh
dotnet build MadLib/MadLib.csproj
```

## Running

```sh
dotnet MadLib/bin/Debug/net8.0/MadLib.dll
```

Example session (story 1):

```
Welcome to Mad Libs!
Choose a story:
  1 - Roses
  2 - The Hungry Fox
  3 - The Grumpy Dragon
Enter your choice (1-3): 1
Enter a colour: pink
Enter a plural noun: dogs
Enter a thing: ice cream
Enter an adjective: fluffy
Enter an animal: cat
Enter an adverb: gracefully
Enter a noun: tree

Roses are pink
dogs are blue
I love ice cream
Just like fluffy cat
dancing gracefully under the tree
```

Example session (story 2):

```
Welcome to Mad Libs!
Choose a story:
  1 - Roses
  2 - The Hungry Fox
  3 - The Grumpy Dragon
Enter your choice (1-3): 2
Enter an adjective: sneaky
Enter an animal: fox
Enter a place: kitchen
Enter a food: chicken
Enter a verb: yelled

Last night, a sneaky fox
sneaked into my kitchen
and ate all of my chicken.
"Get out!" I yelled.
But the fox just yelled
and disappeared into the night.
```

Example session (story 3):

```
Welcome to Mad Libs!
Choose a story:
  1 - Roses
  2 - The Hungry Fox
  3 - The Grumpy Dragon
Enter your choice (1-3): 3
Enter an adjective: fierce
Enter a creature: dragon
Enter a place: cave
Enter a food: cheese
Enter an exclamation: ROAR

Long ago, a fierce dragon
lived in the cave.
It was always grumpy about its cheese.
"ROAR!" it roared.
and it grumbled back into the cave.
```

## Input

You are asked for a story — its **number** (`1` up to the number of loaded
stories, the canonical form), or its **title**, or a **unique prefix** of a
title, all case-insensitive — then a word for each slot in that story. The
prompts are plain text, so any word works — the funnier the word, the funnier
the story.

## Adding a story

At startup, the program looks for a `stories.json` file **next to the
executable** (`AppContext.BaseDirectory` — for example
`MadLib/bin/Debug/net8.0/stories.json` or
`MadLib/bin/Debug/net472/stories.json`).

- **Default fallback**: no `stories.json` is shipped with the repository (it is
  your own story pack file). If `stories.json` is not present, the game prints
  `stories.json not found — using the built-in default stories.` and uses the 3
  embedded stories from `GetStories()`.
- **Schema**: a JSON object with a `"stories"` array. Each story has a
  `"title"`, a `"slots"` array of `{ "prompt", "name" }` objects, and a
  `"lines"` array of template strings using `{token}` placeholders. Unknown
  extra top-level, story, or slot keys are ignored for forward compatibility.
- **Slot names**: slot names must be ASCII letters only (`[A-Za-z]+`), matching
  the `{[A-Za-z]+}` placeholders scanned in template lines.

Minimal 1-slot `stories.json`:

```json
{
  "stories": [
    {
      "title": "Space Picnic",
      "slots": [
        { "prompt": "Enter an adjective: ", "name": "adjective" }
      ],
      "lines": [
        "We packed a {adjective} lunch in orbit."
      ]
    }
  ]
}
```

- **Validation (loud failure)**: if `stories.json` exists, it is read, parsed,
  and validated completely before the game starts — never half-loaded. Any of
  the following prints an error to `stderr` naming the story (and bad token or
  slot when applicable) and exits with code `1`:
  - unreadable file (I/O or permission error),
  - malformed JSON, wrong top-level shape, or an empty `"stories"` array,
  - a missing or empty `"title"`,
  - an empty `"slots"` or `"lines"` array,
  - a slot with a missing/empty `"prompt"` or `"name"`, or a non-letter `"name"`,
  - duplicate slot names within the same story,
  - a `{token}` in `"lines"` that does not match any slot in that story.

## Edge cases

- **End of input** (for example when the program is run from a pipe and the input
  runs out) ends the session with a friendly message instead of printing a broken,
  empty story.
- **Invalid story choice** (anything other than a story number from `1` up to
  the number of stories, or a title / unique title prefix that matches exactly
  one story) prints
  `Invalid choice - please enter 1-3 or a story title.` and asks again,
  instead of silently starting a story. The range in the message is built from
  the story data, so it stays correct when a story is added.
- **Empty word** (a blank or whitespace-only line) is re-asked instead of being
  formatted into the story as a blank slot.
- **Play again** accepts yes case-insensitively and trimmed (`y`, `Y`, `yes`,
  ` y ` all play again); anything else ends the game.

## Layout

- `MadLib/Program.cs` — the console game, `Slot`/`Story` data model, embedded
  default stories (`GetStories()`), and `stories.json` loader/validator
  (`StoryFile` / `LoadStories`).
- `MadLib/MadLib.csproj` — multi-target SDK project (`net472` + `net8.0`, with
  `System.Text.Json` referenced for `net472`).
- `MadLib.Tests/Program.cs` — zero-dependency console unit test suite.
- `tests/smoke.sh` — shared POSIX `sh` cross-platform smoke runner used locally
  and by both CI jobs.
- `.github/workflows/ci.yml` — Linux (`net8.0`) and Windows (`net472`) CI jobs.

## Tests

The repository includes a zero-dependency unit test project (`MadLib.Tests`,
**177 assertions**) that exercises `Story.Fill`, `Story.CheckSlots` /
`Story.FindUnknownTokens`, `Program.FindStory`, `Program.IsYes`, and
`Program.LoadStories` (fallback, valid fixtures, unknown tokens, duplicate
slots, invalid shapes/malformed JSON, and embedded-pack JSON round-trip)
directly without running `Main`:

```sh
dotnet run --project MadLib.Tests/MadLib.Tests.csproj
```

End-to-end smoke checks live in the shared cross-platform runner
[`tests/smoke.sh`](tests/smoke.sh), which normalizes CRLF output and checks
every built-in story, title/prefix selection, play-again handling, EOF
behavior, empty-word re-prompting, whitespace trimming, verbatim token words,
runtime `stories.json` loading/errors, and loud startup failure on unknown
tokens:

```sh
sh tests/smoke.sh "dotnet MadLib/bin/Debug/net8.0/MadLib.dll"
```

The [CI workflow](.github/workflows/ci.yml) builds both targets with the .NET
SDK (`dotnet build`), runs the `MadLib.Tests` unit suite on Linux, and invokes
the same `tests/smoke.sh` script in both jobs: the Linux job drives the
`net8.0` build via `dotnet`, and the Windows job drives the `net472` executable
(`MadLib/bin/Debug/net472/MadLib.exe`) through the exact same smoke runner.

## License

GPL-3.0 — see the [LICENSE](LICENSE) file.
