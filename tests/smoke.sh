#!/bin/sh
# Cross-platform smoke test runner for MadLib (issue #33).
# Runs the same end-to-end checks against either the net8.0 build
# ("dotnet MadLib/bin/Debug/net8.0/MadLib.dll") or the net472 Windows
# executable ("MadLib/bin/Debug/net472/MadLib.exe").
set -eu

if [ "$#" -lt 1 ] || [ -z "$1" ]; then
    echo "Usage: sh tests/smoke.sh \"<launch command>\"" >&2
    exit 2
fi

CMD=$1

case "$CMD" in
    *net472*) TFM=net472 ;;
    *)        TFM=net8.0 ;;
esac

# Split $CMD into an optional launcher prefix ($RUNNER, e.g. "dotnet" or "mono")
# and the binary path ($BIN_PATH, the last whitespace-separated token).
RUNNER=""
BIN_PATH=""
for arg in $CMD; do
    if [ -n "$BIN_PATH" ]; then
        if [ -n "$RUNNER" ]; then
            RUNNER="$RUNNER $BIN_PATH"
        else
            RUNNER=$BIN_PATH
        fi
    fi
    BIN_PATH=$arg
done
BIN_DIR=$(dirname "$BIN_PATH")
BIN_BASE=$(basename "$BIN_PATH")

TMP_ROOT="/tmp/madlib-smoke-$$"
BADSTORY_DIR="/tmp/badstory"
OUT_FILE="$TMP_ROOT/out.txt"
ERR_FILE="$TMP_ROOT/err.txt"

cleanup() {
    rm -rf "$TMP_ROOT" "$BADSTORY_DIR"
}
trap cleanup EXIT

mkdir -p "$TMP_ROOT"

fail() {
    echo "SMOKE FAIL: $1" >&2
    exit 1
}

# Run $CMD with the given printf-%b input, strip CR once here for all tests,
# store combined output in $OUT, and fail if the exit code is non-zero.
run_ok() {
    rc=0
    printf '%b' "$1" | $CMD > "$OUT_FILE" 2>&1 || rc=$?
    OUT=$(tr -d '\r' < "$OUT_FILE")
    if [ "$rc" -ne 0 ]; then
        printf '%s\n' "$OUT" >&2
        fail "expected exit 0 for '$CMD', got $rc"
    fi
}

assert_grep() {
    if ! printf '%s\n' "$1" | grep -q -- "$2"; then
        printf '%s\n' "$1" >&2
        fail "$3 (expected output to match: $2)"
    fi
}

assert_not_grep() {
    if printf '%s\n' "$1" | grep -q -- "$2"; then
        printf '%s\n' "$1" >&2
        fail "$3 (did not expect output to match: $2)"
    fi
}

assert_count() {
    actual=$(printf '%s\n' "$1" | grep -c -- "$2" || true)
    if [ "$actual" -ne "$3" ]; then
        printf '%s\n' "$1" >&2
        fail "$4 (expected $3 matches for '$2', got $actual)"
    fi
}

assert_eq() {
    if [ "$1" != "$2" ]; then
        fail "$3 (expected '$1', got '$2')"
    fi
}

# 1. Story 1: inputs flow into the story (and fallback notice prints when no stories.json exists).
run_ok '1\npink\ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\n\n'
assert_grep "$OUT" 'stories.json not found' "story 1 fallback notice"
assert_grep "$OUT" 'using the built-in default stories.' "story 1 fallback default pack notice"
assert_grep "$OUT" 'Roses are pink' "story 1 colour"
assert_grep "$OUT" 'dogs are blue' "story 1 pluralNoun"
assert_grep "$OUT" 'I love ice cream' "story 1 thing"
assert_grep "$OUT" 'fluffy cat' "story 1 adjective + animal"
assert_grep "$OUT" 'dancing gracefully under the tree' "story 1 adverb + noun"

# 2. Story 2: both templates selectable.
run_ok '2\nsneaky\nfox\nkitchen\nchicken\nyelled\n\n'
assert_grep "$OUT" 'sneaky fox' "story 2 adjective + animal"
assert_grep "$OUT" 'sneaked into my kitchen' "story 2 place"
assert_grep "$OUT" 'ate all of my chicken' "story 2 food"
assert_grep "$OUT" 'I yelled' "story 2 verb"

# 3. Story 3: The Grumpy Dragon selectable (#16).
run_ok '3\n  fierce  \ndragon\ncave\ncheese\nROAR\nn\n'
assert_grep "$OUT" 'Long ago, a fierce dragon' "story 3 adjective + creature"
assert_grep "$OUT" 'lived in the cave.' "story 3 place"
assert_grep "$OUT" 'It was always grumpy about its cheese.' "story 3 food"
assert_grep "$OUT" '"ROAR!" it roared.' "story 3 exclamation"
LINE=$(printf '%s\n' "$OUT" | grep '^and it grumbled')
assert_eq "and it grumbled back into the cave." "$LINE" "story 3 reused place slot"

# 4. Play-again loop: 'y' re-enters, 'n' exits (#8).
run_ok '1\npink\ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\ny\n2\nsneaky\nfox\nkitchen\nchicken\nyelled\nn\n'
assert_count "$OUT" 'Welcome to Mad Libs!' 2 "play-again loop welcome count"
assert_count "$OUT" 'Play again?' 2 "play-again loop prompt count"

# 5. EOF ends cleanly, no empty story (#5).
run_ok ''
assert_grep "$OUT" 'No more input - goodbye' "EOF goodbye message"
assert_not_grep "$OUT" 'Roses are $' "EOF does not print empty story"

# 6. EOF mid-story 2 ends cleanly.
run_ok '2\nsneaky\n'
assert_grep "$OUT" 'No more input - goodbye' "EOF mid-story goodbye message"
assert_not_grep "$OUT" 'disappeared into the night' "EOF mid-story does not finish story"

# 7. Invalid choice rejected, then valid re-choice works (#9, #19).
run_ok '9\nabc\n2\nsneaky\nfox\nkitchen\nchicken\nyelled\nn\n'
assert_count "$OUT" 'Invalid choice - please enter 1-3 or a story title.' 2 "invalid numeric/text choice errors"
assert_grep "$OUT" 'sneaky fox' "valid re-choice starts story 2"
assert_not_grep "$OUT" 'Roses are' "invalid choice does not start story 1"

# 8. Story selection by title or unique prefix (#24).
run_ok 'The Hungry\nsneaky\nfox\nkitchen\nchicken\nyelled\nn\n'
assert_grep "$OUT" 'sneaky fox' "prefix 'The Hungry' selects story 2"
assert_not_grep "$OUT" 'Roses are' "prefix 'The Hungry' does not select story 1"

run_ok 'THE GRUMPY\nfierce\ndragon\ncave\ncheese\nROAR\nn\n'
assert_grep "$OUT" 'Long ago, a fierce dragon' "uppercase prefix 'THE GRUMPY' selects story 3"

run_ok 'the\nzzz\n1\npink\ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\nn\n'
assert_count "$OUT" 'Invalid choice - please enter 1-3 or a story title.' 2 "ambiguous prefix 'the' and unknown 'zzz' rejected"
assert_grep "$OUT" 'Roses are pink' "numeric fallback after rejected prefixes works"

# 9. Empty word re-asked, story still fills (#11).
run_ok '1\n\n  \npink\ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\nn\n'
assert_count "$OUT" "Please enter a word - it can't be empty." 2 "blank and whitespace words re-asked"
assert_grep "$OUT" 'Roses are pink' "story fills after blank words"

# 10. Play-again accepts Y/yes/' y ', rejects N (#10).
run_ok '1\npink\ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\nY\n2\nsneaky\nfox\nkitchen\nchicken\nyelled\nn\n'
assert_count "$OUT" 'Welcome to Mad Libs!' 2 "play-again accepts Y"

run_ok '1\npink\ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\nyes\n2\nsneaky\nfox\nkitchen\nchicken\nyelled\nn\n'
assert_count "$OUT" 'Welcome to Mad Libs!' 2 "play-again accepts yes"

run_ok '1\npink\ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\n y \n2\nsneaky\nfox\nkitchen\nchicken\nyelled\nn\n'
assert_count "$OUT" 'Welcome to Mad Libs!' 2 "play-again accepts padded y"

run_ok '1\npink\ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\nN\n'
assert_count "$OUT" 'Welcome to Mad Libs!' 1 "play-again rejects N"

# 11. Whitespace-padded word is trimmed in the story (#13).
run_ok '1\n  pink  \ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\nn\n'
LINE=$(printf '%s\n' "$OUT" | grep '^Roses are')
assert_eq "Roses are pink" "$LINE" "story 1 trims padded word"

run_ok '2\n sneaky \nfox\nkitchen\nchicken\nyelled\nn\n'
LINE=$(printf '%s\n' "$OUT" | grep '^Last night')
assert_eq "Last night, a sneaky fox" "$LINE" "story 2 trims padded word"

# 12. Player word containing a slot token is kept verbatim (#23).
run_ok '1\n{animal}\ndogs\nice cream\nfluffy\ncat\ngracefully\ntree\nn\n'
assert_grep "$OUT" 'Roses are {animal}' "token-in-word kept verbatim"
assert_grep "$OUT" 'Just like fluffy cat' "real animal slot still filled"

# 13. Runtime stories.json next to the exe: valid custom pack + loud failures (#32).
CUSTOM_DIR="$TMP_ROOT/custom-app"
mkdir -p "$CUSTOM_DIR"
cp -R "$BIN_DIR/." "$CUSTOM_DIR"
if [ -n "$RUNNER" ]; then
    CUSTOM_CMD="$RUNNER $CUSTOM_DIR/$BIN_BASE"
else
    CUSTOM_CMD="$CUSTOM_DIR/$BIN_BASE"
fi

cat <<'EOF' > "$CUSTOM_DIR/stories.json"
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
EOF

rc=0
printf '1\ncosmic\nn\n' | $CUSTOM_CMD > "$OUT_FILE" 2>&1 || rc=$?
OUT=$(tr -d '\r' < "$OUT_FILE")
if [ "$rc" -ne 0 ]; then
    printf '%s\n' "$OUT" >&2
    fail "custom stories.json expected exit 0, got $rc"
fi
assert_grep "$OUT" 'We packed a cosmic lunch in orbit.' "custom stories.json plays custom story"
assert_not_grep "$OUT" 'stories.json not found' "custom stories.json suppresses fallback notice"

# Invalid stories.json (unknown token) fails loudly with non-zero exit.
cat <<'EOF' > "$CUSTOM_DIR/stories.json"
{
  "stories": [
    {
      "title": "Bad JSON Story",
      "slots": [
        { "prompt": "Enter a noun: ", "name": "noun" }
      ],
      "lines": [
        "A {noun} found a {bogus}."
      ]
    }
  ]
}
EOF

if $CUSTOM_CMD > "$OUT_FILE" 2> "$ERR_FILE"; then
    fail "expected non-zero exit for stories.json with unknown token"
fi
ERR=$(tr -d '\r' < "$ERR_FILE")
assert_grep "$ERR" 'Bad JSON Story' "unknown-token stories.json error names story"
assert_grep "$ERR" 'bogus' "unknown-token stories.json error names bad token"

# Malformed stories.json fails loudly with non-zero exit.
printf '{ not valid json\n' > "$CUSTOM_DIR/stories.json"
if $CUSTOM_CMD > "$OUT_FILE" 2> "$ERR_FILE"; then
    fail "expected non-zero exit for malformed stories.json"
fi
ERR=$(tr -d '\r' < "$ERR_FILE")
assert_grep "$ERR" 'stories.json' "malformed stories.json error mentions stories.json"

# 14. Unknown {token} in built-in template fails loudly at startup (#20).
rm -rf "$BADSTORY_DIR"
mkdir -p "$BADSTORY_DIR"
sed 's/{exclamation}/{exclamtion}/' MadLib/Program.cs > "$BADSTORY_DIR/Program.cs"
cp MadLib/MadLib.csproj "$BADSTORY_DIR/MadLib.csproj"
dotnet build "$BADSTORY_DIR/MadLib.csproj" -f "$TFM" -o "$BADSTORY_DIR/out" -v q

if [ "$TFM" = "net472" ]; then
    BAD_BIN="$BADSTORY_DIR/out/MadLib.exe"
else
    BAD_BIN="$BADSTORY_DIR/out/MadLib.dll"
fi
if [ -n "$RUNNER" ]; then
    BAD_CMD="$RUNNER $BAD_BIN"
else
    BAD_CMD="$BAD_BIN"
fi

if $BAD_CMD > "$BADSTORY_DIR/stdout.txt" 2> "$BADSTORY_DIR/stderr.txt"; then
    fail "expected a non-zero exit for a story with an unknown token"
fi
BAD_ERR=$(tr -d '\r' < "$BADSTORY_DIR/stderr.txt")
assert_grep "$BAD_ERR" 'exclamtion' "unknown built-in token error names exclamtion"

echo "All smoke tests passed ($CMD)."
