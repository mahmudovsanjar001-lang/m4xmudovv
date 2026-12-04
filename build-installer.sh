#!/usr/bin/env bash
#
# Cross-platform build script for m4xmudovv.
#
# Publishes the self-contained Windows x64 app and, when Inno Setup is
# available, builds the Windows installer. Works on Linux, macOS and Windows
# (Git Bash / WSL). The app itself still runs only on Windows.
#
# Usage: ./build-installer.sh [--publish-only] [--clean] [--help]

set -euo pipefail

usage() {
    cat <<'EOF'
Usage: ./build-installer.sh [options]

Publishes the self-contained Windows x64 application to publish/ and builds
dist/m4xmudovv-Setup.exe when the Inno Setup compiler (ISCC) is available.

Options:
  --publish-only  Publish the app and skip the Windows installer step.
  --clean         Remove publish/ and dist/ before building.
  --help          Show this help and exit.

ISCC is looked up in this order:
  1. the ISCC environment variable
  2. iscc on PATH
  3. the default Inno Setup 6 install locations on Windows
  4. Wine plus an ISCC.exe in a Wine prefix (Linux/macOS)

If ISCC is not found, the publish output is kept and the script exits 0 with
a warning. Install Inno Setup from https://jrsoftware.org/isdl.php to build
the installer.
EOF
}

PUBLISH_ONLY=0
CLEAN=0

while [ "$#" -gt 0 ]; do
    case "$1" in
        --publish-only)
            PUBLISH_ONLY=1
            ;;
        --clean)
            CLEAN=1
            ;;
        --help|-h)
            usage
            exit 0
            ;;
        *)
            echo "Unknown option: $1" >&2
            echo "Run ./build-installer.sh --help for usage." >&2
            exit 2
            ;;
    esac
    shift
done

# Resolve the script directory so the build works from any working directory.
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR"

echo "==> m4xmudovv build"
echo "    Directory: $SCRIPT_DIR"

if [ "$CLEAN" -eq 1 ]; then
    echo "==> Cleaning publish/ and dist/"
    rm -rf publish dist
fi

echo "==> Publishing self-contained Windows x64 app to publish/"
if ! dotnet publish src/m4xmudovv/m4xmudovv.csproj \
    -c Release \
    -r win-x64 \
    --self-contained true \
    -p:PublishReadyToRun=true \
    -p:DebugType=None \
    -p:DebugSymbols=false \
    -o publish; then
    echo "" >&2
    echo "ERROR: dotnet publish failed. Fix the errors above and try again." >&2
    exit 1
fi

if [ ! -f publish/m4xmudovv.exe ]; then
    echo "" >&2
    echo "ERROR: publish/m4xmudovv.exe was not produced." >&2
    exit 1
fi

echo "    Published: publish/m4xmudovv.exe"

if [ "$PUBLISH_ONLY" -eq 1 ]; then
    echo "==> --publish-only: skipping the Windows installer step."
    echo "DONE: publish/"
    exit 0
fi

# ---------------------------------------------------------------------------
# Locate the Inno Setup compiler.
# ---------------------------------------------------------------------------

is_windows=0
case "$(uname -s)" in
    MINGW*|MSYS*|CYGWIN*) is_windows=1 ;;
esac

wine_cmd=""
if command -v wine >/dev/null 2>&1; then
    wine_cmd="$(command -v wine)"
fi

ISCC_PATH=""
ISCC_VIA_WINE=0

try_iscc() {
    # Sets ISCC_PATH on success. Returns 0 when a usable compiler was found.
    local candidate="$1"
    if [ -n "$candidate" ] && [ -f "$candidate" ]; then
        ISCC_PATH="$candidate"
        return 0
    fi
    return 1
}

# 1. Explicit ISCC environment variable.
if [ -n "${ISCC:-}" ]; then
    if try_iscc "$ISCC"; then
        :
    else
        echo "WARNING: ISCC is set to '$ISCC' but no such file exists." >&2
    fi
fi

# 2. iscc on PATH.
if [ -z "$ISCC_PATH" ] && command -v iscc >/dev/null 2>&1; then
    ISCC_PATH="$(command -v iscc)"
fi

# Read a Windows-style environment variable from Git Bash / WSL and convert it
# to a POSIX path. Variable names such as "ProgramFiles(x86)" cannot be expanded
# directly in bash, so printenv + cygpath are used.
windows_env_dir() {
    local name="$1" value
    value="$(printenv "$name" 2>/dev/null || true)"
    [ -n "$value" ] || return 1
    if command -v cygpath >/dev/null 2>&1; then
        cygpath -u "$value"
    else
        printf '%s\n' "$value"
    fi
}

# 3. Default Inno Setup 6 locations on Windows.
if [ -z "$ISCC_PATH" ]; then
    icss_candidates=(
        "/c/Program Files (x86)/Inno Setup 6/ISCC.exe"
        "/c/Program Files/Inno Setup 6/ISCC.exe"
        "/mnt/c/Program Files (x86)/Inno Setup 6/ISCC.exe"
        "/mnt/c/Program Files/Inno Setup 6/ISCC.exe"
    )
    if dir="$(windows_env_dir 'ProgramFiles(x86)')"; then
        icss_candidates+=("$dir/Inno Setup 6/ISCC.exe")
    fi
    if dir="$(windows_env_dir 'ProgramFiles')"; then
        icss_candidates+=("$dir/Inno Setup 6/ISCC.exe")
    fi
    if dir="$(windows_env_dir 'LOCALAPPDATA')"; then
        icss_candidates+=("$dir/Programs/Inno Setup 6/ISCC.exe")
    fi
    for candidate in "${icss_candidates[@]}"; do
        if try_iscc "$candidate"; then
            break
        fi
    done
fi

# 4. Wine plus ISCC.exe inside a Wine prefix.
if [ -z "$ISCC_PATH" ] && [ -n "$wine_cmd" ]; then
    wine_candidates=(
        "${WINEPREFIX:-$HOME/.wine}/drive_c/Program Files (x86)/Inno Setup 6/ISCC.exe"
        "${WINEPREFIX:-$HOME/.wine}/drive_c/Program Files/Inno Setup 6/ISCC.exe"
    )
    for candidate in "${wine_candidates[@]}"; do
        if try_iscc "$candidate"; then
            ISCC_VIA_WINE=1
            break
        fi
    done
fi

# An ISCC.exe found natively on Linux/macOS must be run through Wine, unless
# the current system is Windows (Git Bash / MSYS / Cygwin execute .exe files).
if [ -n "$ISCC_PATH" ] && [ "$is_windows" -eq 0 ]; then
    case "$ISCC_PATH" in
        *.exe|*.EXE)
            if [ -n "$wine_cmd" ]; then
                ISCC_VIA_WINE=1
            else
                echo "" >&2
                echo "ERROR: found a Windows ISCC.exe but Wine is not installed:" >&2
                echo "       $ISCC_PATH" >&2
                echo "       Install Wine or run the build on Windows." >&2
                exit 1
            fi
            ;;
    esac
fi

if [ -z "$ISCC_PATH" ]; then
    echo ""
    echo "WARNING: Inno Setup compiler (ISCC) was not found."
    echo "         The application was published successfully to publish/, but the"
    echo "         Windows-only installer step was skipped."
    echo ""
    echo "         To build dist/m4xmudovv-Setup.exe, install Inno Setup 6:"
    echo "             https://jrsoftware.org/isdl.php"
    echo "         Then re-run ./build-installer.sh (or set ISCC=/path/to/ISCC.exe)."
    echo "         Linux/macOS can also run a Windows ISCC.exe through Wine."
    echo ""
    echo "DONE: publish/ (installer skipped)"
    exit 0
fi

echo "==> Building Windows installer with Inno Setup"
echo "    ISCC: $ISCC_PATH"
if [ "$ISCC_VIA_WINE" -eq 1 ]; then
    echo "    Runner: wine"
    if [ -z "$wine_cmd" ]; then
        echo "" >&2
        echo "ERROR: ISCC is a Windows executable but Wine is not installed." >&2
        echo "       Install Wine or run the build on Windows." >&2
        exit 1
    fi
    if ! "$wine_cmd" "$ISCC_PATH" "installer/m4xmudovv.iss"; then
        echo "" >&2
        echo "ERROR: Inno Setup failed to build the installer." >&2
        exit 1
    fi
else
    if ! "$ISCC_PATH" "installer/m4xmudovv.iss"; then
        echo "" >&2
        echo "ERROR: Inno Setup failed to build the installer." >&2
        exit 1
    fi
fi

if [ ! -f dist/m4xmudovv-Setup.exe ]; then
    echo "" >&2
    echo "ERROR: Inno Setup finished but dist/m4xmudovv-Setup.exe is missing." >&2
    exit 1
fi

echo ""
echo "DONE: dist/m4xmudovv-Setup.exe"
