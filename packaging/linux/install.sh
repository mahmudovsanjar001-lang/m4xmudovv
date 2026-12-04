#!/usr/bin/env bash
# Per-user installer for the m4xmudovv Linux (Avalonia) shell.
# Publishes a self-contained linux-x64 build and installs it under XDG paths.
# No root privileges and no sudo: everything lives in the current user's home.
set -euo pipefail

readonly SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
readonly REPO_ROOT="$(cd -- "$SCRIPT_DIR/../.." && pwd)"
readonly PROJECT="$REPO_ROOT/src/m4xmudovv.Linux/m4xmudovv.Linux.csproj"
readonly LOGO="$REPO_ROOT/src/m4xmudovv/Assets/m4xmudovv-logo.png"
readonly DESKTOP_SOURCE="$SCRIPT_DIR/m4xmudovv.desktop"

readonly DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
readonly BIN_HOME="${XDG_BIN_HOME:-$HOME/.local/bin}"
# Application files live apart from the user's library/settings/logs, so a
# reinstall or uninstall can remove the program without touching user data.
readonly APP_DIR="${M4XMUDOVV_HOME:-$HOME/.local/opt/m4xmudovv}"
readonly USER_DATA_DIR="$DATA_HOME/m4xmudovv"
readonly BIN_LINK="$BIN_HOME/m4xmudovv"
readonly DESKTOP_DIR="$DATA_HOME/applications"
readonly DESKTOP_FILE="$DESKTOP_DIR/m4xmudovv.desktop"
readonly ICON_DIR="$DATA_HOME/icons/hicolor/256x256/apps"
readonly ICON_FILE="$ICON_DIR/m4xmudovv.png"
readonly PUBLISH_ONLY_DIR="$REPO_ROOT/publish-linux"

STAGING_DIR=""

usage() {
    cat <<EOF
Usage: $(basename -- "$0") [OPTION]

Publish the m4xmudovv Linux (Avalonia) shell and install it for the current user.

Options:
  (no option)     Build and install the app, launcher, desktop entry and icon.
  --publish-only  Publish the self-contained linux-x64 build to:
                    $PUBLISH_ONLY_DIR
  --uninstall     Remove the installed app, launcher, desktop entry and icon.
  -h, --help      Show this help and exit.

Install locations (respecting XDG variables):
  Application  $APP_DIR
  Launcher     $BIN_LINK
  Desktop file $DESKTOP_FILE
  Icon         $ICON_FILE
  User data    $USER_DATA_DIR   (library, settings, logs, thumbnails)

The script never uses sudo. Run it as your normal user, not as root.
Set M4XMUDOVV_HOME to install the program somewhere other than \$HOME/.local/opt/m4xmudovv.
EOF
}

require_non_root() {
    if [[ "${EUID:-$(id -u)}" -eq 0 ]]; then
        echo "Refusing to run as root." >&2
        echo "This installer only writes to your own home directory; run it as your normal user without sudo." >&2
        exit 1
    fi
}

require_dotnet() {
    if ! command -v dotnet >/dev/null 2>&1; then
        echo "Error: dotnet was not found in PATH. Install the .NET 8 SDK first." >&2
        exit 1
    fi
}

publish_app() {
    local output_dir="$1"

    require_dotnet
    rm -rf -- "$output_dir"
    mkdir -p -- "$output_dir"
    dotnet publish "$PROJECT" \
        -c Release \
        -r linux-x64 \
        --self-contained true \
        -o "$output_dir"
}

refresh_desktop_caches() {
    # These tools are optional. Missing tools and failed cache refreshes are harmless.
    if command -v update-desktop-database >/dev/null 2>&1; then
        update-desktop-database "$DESKTOP_DIR" >/dev/null 2>&1 || true
    fi
    if command -v gtk-update-icon-cache >/dev/null 2>&1; then
        gtk-update-icon-cache -f -t "$DATA_HOME/icons/hicolor" >/dev/null 2>&1 || true
    fi
}

install_icon() {
    install -d -- "$ICON_DIR"
    if command -v magick >/dev/null 2>&1; then
        magick "$LOGO" -resize 256x256 "$ICON_FILE"
    elif command -v convert >/dev/null 2>&1; then
        convert "$LOGO" -resize 256x256 "$ICON_FILE"
    else
        # The supplied logo is larger than 256 px but still a valid PNG icon.
        install -m 0644 -- "$LOGO" "$ICON_FILE"
        echo "Note: ImageMagick not found; installed the original logo PNG without resizing." >&2
    fi
}

install_desktop_entry() {
    # Point at the installed executable instead of relying on ~/.local/bin being in the
    # desktop session's PATH, which is not guaranteed on every distribution.
    local executable="$APP_DIR/m4xmudovv.Linux"
    local escaped="${executable//\\/\\\\}"
    escaped="${escaped//&/\\&}"
    escaped="${escaped//|/\\|}"
    sed "s|^Exec=.*|Exec=\"$escaped\"|" "$DESKTOP_SOURCE" > "$DESKTOP_FILE"
    chmod 0644 -- "$DESKTOP_FILE"
}

cleanup() {
    if [[ -n "$STAGING_DIR" ]]; then
        rm -rf -- "$STAGING_DIR"
    fi
}

install_app() {
    require_non_root
    require_dotnet

    STAGING_DIR="$(mktemp -d "${TMPDIR:-/tmp}/m4xmudovv-install.XXXXXX")"
    trap cleanup EXIT

    echo "Publishing the self-contained linux-x64 build..."
    publish_app "$STAGING_DIR"

    if [[ ! -x "$STAGING_DIR/m4xmudovv.Linux" ]]; then
        echo "Error: publish output is missing the m4xmudovv.Linux executable." >&2
        exit 1
    fi

    echo "Installing application files..."
    # The directory holds only program files; the library and settings are
    # stored separately in $USER_DATA_DIR, so replacing it is safe.
    rm -rf -- "$APP_DIR"
    install -d -- "$APP_DIR" "$BIN_HOME" "$DESKTOP_DIR"
    cp -a -- "$STAGING_DIR/." "$APP_DIR/"
    chmod +x -- "$APP_DIR/m4xmudovv.Linux"

    echo "Installing launcher and desktop integration..."
    ln -sfn -- "$APP_DIR/m4xmudovv.Linux" "$BIN_LINK"
    install_desktop_entry
    install_icon
    refresh_desktop_caches

    cat <<EOF

Installed m4xmudovv (Linux shell):
  Application  $APP_DIR
  Launcher     $BIN_LINK -> $APP_DIR/m4xmudovv.Linux
  Desktop file $DESKTOP_FILE
  Icon         $ICON_FILE
  User data    $USER_DATA_DIR

Launch it from your application menu or run: m4xmudovv
Uninstall with: $(basename -- "$0") --uninstall
EOF

    case ":$PATH:" in
        *":$BIN_HOME:"*) ;;
        *)
            echo
            echo "Note: $BIN_HOME is not in PATH. Add it to run 'm4xmudovv' from a terminal."
            ;;
    esac
}

uninstall_app() {
    require_non_root

    echo "Removing m4xmudovv (Linux shell)..."
    if [[ -d "$APP_DIR" ]]; then
        rm -rf -- "$APP_DIR"
        echo "  removed $APP_DIR"
    fi
    if [[ -e "$BIN_LINK" || -L "$BIN_LINK" ]]; then
        rm -f -- "$BIN_LINK"
        echo "  removed $BIN_LINK"
    fi
    if [[ -e "$DESKTOP_FILE" ]]; then
        rm -f -- "$DESKTOP_FILE"
        echo "  removed $DESKTOP_FILE"
    fi
    if [[ -e "$ICON_FILE" ]]; then
        rm -f -- "$ICON_FILE"
        echo "  removed $ICON_FILE"
    fi

    refresh_desktop_caches
    echo "Uninstalled m4xmudovv."
    if [[ -d "$USER_DATA_DIR" ]] && [[ -n "$(ls -A -- "$USER_DATA_DIR" 2>/dev/null)" ]]; then
        echo "Your library, settings, logs and thumbnails remain in $USER_DATA_DIR."
        echo "Delete that directory yourself for a completely clean removal."
    fi
}

publish_only() {
    require_non_root

    echo "Publishing the self-contained linux-x64 build to $PUBLISH_ONLY_DIR..."
    publish_app "$PUBLISH_ONLY_DIR"
    echo
    echo "Published to: $PUBLISH_ONLY_DIR"
    echo "Run it with:  $PUBLISH_ONLY_DIR/m4xmudovv.Linux"
}

case "${1:-}" in
    "")
        install_app
        ;;
    --publish-only)
        publish_only
        ;;
    --uninstall)
        uninstall_app
        ;;
    -h|--help)
        usage
        ;;
    *)
        echo "Unknown option: $1" >&2
        echo >&2
        usage >&2
        exit 2
        ;;
esac
