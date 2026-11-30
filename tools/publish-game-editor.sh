#!/bin/sh
# Publish the game editor and odj-save into the game's publish folder, sharing its runtime files
# (docs/GAME_EDITOR.md, "Packaging"; docs/RELEASING.md). tools/pack-release.sh runs it for win-x64,
# win-arm64 and linux-x64, tools/pack-macos.sh for osx-arm64, each right after publishing the game.
#
#   sh tools/publish-game-editor.sh <runtime> <game publish folder> [publish options...]
#       publishes src/OpenDejenol.SaveTool and src/OpenDejenol.SaveTool.Cli for <runtime>, Release,
#       self-contained, not single-file, with the same publish options the game was published with
#       (so Mordor.Core is the same build), into a scratch folder; then merges them in (below)
#   sh tools/publish-game-editor.sh --merge <tool publish folder> <game publish folder>
#       the merge alone, on two folders already published (what the tool's checks run)
#
# The merge is the check that the three programs share one .NET and one Avalonia: every file the
# tool's publish has that is not the tool's own (OpenDejenol.GameEditor.* and odj-save.*) must be in
# the game's folder already, byte for byte - the runtime, Avalonia, SkiaSharp, Mordor.Core. A file
# that differs, or one the game does not ship, stops it with FAIL and nothing is copied: change the
# tool's packages to the game's (src/Mordor.App/Mordor.App.csproj), not the other way round. Then the
# tool's own files are copied in, each program's runtimeconfig is held to the game's .NET, and each
# program is checked to be built for the runtime asked for.

set -u
die() { echo "  FAIL  $*"; exit 1; }

# the tool's own files, at the top of its publish
own() {
    case "$1" in
        OpenDejenol.GameEditor|OpenDejenol.GameEditor.exe|OpenDejenol.GameEditor.dll|OpenDejenol.GameEditor.pdb) return 0 ;;
        OpenDejenol.GameEditor.deps.json|OpenDejenol.GameEditor.runtimeconfig.json) return 0 ;;
        odj-save|odj-save.exe|odj-save.dll|odj-save.pdb|odj-save.deps.json|odj-save.runtimeconfig.json) return 0 ;;
    esac
    return 1
}

# the frameworks a runtimeconfig.json names, with their versions, on one line
frameworks() {
    tr -d " \t\r\n" < "$1" | grep -o "\"name\":\"[^\"]*\",\"version\":\"[^\"]*\"" | sort | tr "\n" " "
}

merge() {
    TOOL=$1; GAME=$2
    [ -d "$TOOL" ] || die "there is no tool publish at $TOOL"
    [ -d "$GAME" ] || die "there is no game publish at $GAME"
    if [ -f "$GAME/OpenDejenol.runtimeconfig.json" ]; then GAME_RC="$GAME/OpenDejenol.runtimeconfig.json"
    else die "$GAME is not the game's publish: there is no OpenDejenol.runtimeconfig.json in it"; fi
    LIST=$(cd "$TOOL" && find . -type f | sed "s|^\./||" | sort)
    shared=0
    for f in $LIST; do
        if [ "$f" = "$(basename "$f")" ] && own "$f"; then continue; fi
        [ -f "$GAME/$f" ] || die "the tool brings $f, which the game does not ship: the tool may use only the game's packages"
        cmp -s "$TOOL/$f" "$GAME/$f" || die "the tool's $f is not the game's: the tool must be built with the game's .NET, Avalonia and publish options"
        shared=$((shared + 1))
    done
    echo "  ok    the tool's $shared shared files are the game's, byte for byte"
    want=$(frameworks "$GAME_RC")
    for p in OpenDejenol.GameEditor odj-save; do
        [ -f "$TOOL/$p.runtimeconfig.json" ] || die "no $p.runtimeconfig.json in the tool's publish"
        got=$(frameworks "$TOOL/$p.runtimeconfig.json")
        [ "$got" = "$want" ] || die "$p runs on $got and the game on $want"
    done
    echo "  ok    the tool and odj-save run on the game's .NET ($want)"
    copied=0
    for f in $LIST; do
        if [ "$f" = "$(basename "$f")" ] && own "$f"; then
            cp "$TOOL/$f" "$GAME/$f" || die "could not copy $f into $GAME"
            copied=$((copied + 1))
        fi
    done
    for p in OpenDejenol.GameEditor odj-save; do
        [ -f "$GAME/$p.dll" ] && [ -f "$GAME/$p.deps.json" ] && { [ -f "$GAME/$p" ] || [ -f "$GAME/$p.exe" ]; } \
            || die "$p is not whole in $GAME after the copy (its program, dll and deps.json)"
    done
    echo "  ok    the tool's $copied own files copied beside the game"
}

# the program built for the processor and system asked for: the PE header's machine, the ELF
# header's, or the Mach-O header's cpu type
built_for() {
    RID=$1; EXE=$2
    case "$RID" in
        win-*) M=$(od -A n -t x1 -j "$(od -A n -t u4 -j 60 -N 4 "$EXE" | tr -d " ")" -N 6 "$EXE" | tr -d " \n") ;;
        *) M=$(od -A n -t x1 -N 20 "$EXE" | tr -d " \n") ;;
    esac
    case "$RID:$M" in
        win-x64:50450000648*|win-arm64:5045000064aa*|linux-x64:7f454c46*3e00|osx-arm64:cffaedfe0c000001*) return 0 ;;
    esac
    die "$(basename "$EXE") is not built for $RID (header $M)"
}

if [ "${1:-}" = "--merge" ]; then
    [ $# -eq 3 ] || { echo "usage: sh tools/publish-game-editor.sh --merge <tool publish folder> <game publish folder>"; exit 2; }
    merge "$2" "$3"
    exit 0
fi

[ $# -ge 2 ] || { echo "usage: sh tools/publish-game-editor.sh <runtime> <game publish folder> [publish options...]"; exit 2; }
RID=$1; GAME_PUB=$2; shift 2
case "$RID" in win-x64|win-arm64|linux-x64|osx-arm64) ;; *) die "the game ships for win-x64, win-arm64, linux-x64 and osx-arm64, not $RID" ;; esac

cd "$(dirname "$0")/.." || exit 1
if [ -z "${DOTNET:-}" ]; then
    for d in "${DOTNET_ROOT:-}" "${USERPROFILE:+$(cygpath -u "$USERPROFILE" 2>/dev/null)/.dotnet}" "$HOME/.dotnet"; do
        [ -n "$d" ] || continue
        if [ -x "$d/dotnet.exe" ]; then DOTNET="$d/dotnet.exe"; break; fi
        if [ -x "$d/dotnet" ]; then DOTNET="$d/dotnet"; break; fi
    done
    DOTNET="${DOTNET:-dotnet}"
fi
winpath() { if command -v cygpath >/dev/null 2>&1; then cygpath -w "$1"; else echo "$1"; fi; }

WORK=$(mktemp -d "${TMPDIR:-/tmp}/publish-game-editor.XXXXXX") || die "no scratch folder"
trap 'rm -rf "$WORK"' EXIT INT TERM
for proj in src/OpenDejenol.SaveTool/OpenDejenol.SaveTool.csproj src/OpenDejenol.SaveTool.Cli/OpenDejenol.SaveTool.Cli.csproj; do
    echo "== publishing $(basename "$proj" .csproj) (Release, $RID, self-contained)"
    OUT=$("$DOTNET" publish "$proj" -c Release -r "$RID" --self-contained true -p:PublishSingleFile=false "$@" \
          -o "$(winpath "$WORK/tool")" --nologo 2>&1)
    RC=$?
    echo "$OUT" | grep -E "warning|error|->" | sed "s/^/  /"
    [ "$RC" -eq 0 ] || die "the $RID publish of $proj failed (exit $RC)"
    if echo "$OUT" | grep -q -E ": warning "; then die "the $RID publish of $proj has warnings"; fi
done
merge "$WORK/tool" "$GAME_PUB"
case "$RID" in win-*) X=.exe ;; *) X= ;; esac
for p in OpenDejenol.GameEditor odj-save; do built_for "$RID" "$GAME_PUB/$p$X"; done
echo "  ok    OpenDejenol.GameEditor$X and odj-save$X are built for $RID"
