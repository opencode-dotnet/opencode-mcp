#!/bin/sh

message() { printf 'opencode-mcp: %s\n' "$*"; }
refuse() { message "$*" >&2; exit 2; }
failed() { message "Installation failed during $phase." >&2; exit 1; }
try() { "$@" 2>/dev/null || failed; }
line() { sed -n "${1}p" "$data/$2"; }
digest() { if [ "$os" = Darwin ]; then shasum -a 256; else sha256sum; fi < "$1" | cut -c 1-64; }
check_value() {
    case $2 in ''|*'
'*|*"$(printf '\r')"*) refuse "Option requires a value: $1." ;; esac
}
absolute() (
    case $1 in /*) path=$1 ;; *) path=$PWD/$1 ;; esac
    if [ -d "$path" ]; then cd -P "$path" || return 1; printf '%s\n' "$PWD"; return 0; fi
    [ ! -e "$path" ] && [ ! -L "$path" ] || return 1
    parent=$(absolute "$(dirname "$path")") || return 1
    base=$(basename "$path")
    case $base in .) printf '%s\n' "$parent" ;; ..) dirname "$parent" ;; *) printf '%s/%s\n' "${parent%/}" "$base" ;; esac
)

# A data folder with our owner record is ours as a whole. It names the link and says whether we created the link's folder.
read_owner() {
    owned=0; bin_created=0
    [ -d "$install" ] || bin_created=1
    if [ -f "$data/owner" ] && [ "$(line 1 owner)" = opencode-mcp ] && [ "$(line 2 owner)" = "$data" ]; then
        owned=1; bin_created=$(line 4 owner)
        if [ "$uninstall" = 1 ] && [ "$install_given" = 0 ]; then link=$(line 3 owner); install=$(dirname "$link"); fi
        [ "$(line 3 owner)" = "$link" ] || refuse "Installation directory differs from the ownership record: $install."
    elif [ -d "$data" ] && [ -n "$(ls -A "$data" 2>&1)" ]; then refuse "Install collision: $data."
    fi
}
# The command is ours when it is a link into our data folder. Anything else there is foreign and stays.
read_link() {
    active=
    case $(readlink "$link" 2>/dev/null) in
        "$data/versions/"*/opencode-mcp) active=$(dirname "$(readlink "$link")") ;;
        *) if [ -e "$link" ] || [ -L "$link" ]; then refuse "Install collision: $link."; fi ;;
    esac
}
# Finds the block that we added to a startup file. If it is gone, there is nothing to remove. If it was changed, it stays.
find_block() {
    path_owned=0
    [ -f "$data/path.record" ] || return 0
    path_file=$(line 1 path.record); path_kind=$(line 2 path.record); block=$(tail -n +3 "$data/path.record")
    [ -f "$path_file" ] || return 0
    [ ! -L "$path_file" ] || refuse "PATH ownership is ambiguous: $path_file."
    if [ "$path_kind" = fish ]; then found=$(cat "$path_file")
    else
        first=$(grep -Fnx -e "# >>> opencode-mcp $data >>>" "$path_file" | cut -d : -f 1)
        [ -n "$first" ] || return 0
        case $first in *[!0-9]*) refuse "PATH ownership is ambiguous: $path_file." ;; esac
        found=$(sed -n "$first,$((first + 2))p" "$path_file")
    fi
    [ "$found" = "$block" ] || refuse "PATH ownership is ambiguous: $path_file."
    path_owned=1
}
# Chooses the startup file and the block for it, before anything is written.
prepare_path() {
    path_changed=0
    [ "$add_path" = 1 ] && [ "$path_owned" = 0 ] || return 0
    path_kind=0
    case ${SHELL##*/} in
        sh|ash) path_file=$HOME/.profile ;;
        bash) path_file=$HOME/.profile
            for name in .bash_profile .bash_login .profile; do
                if [ -f "$HOME/$name" ]; then path_file=$HOME/$name; break; fi
            done ;;
        zsh) path_file=${ZDOTDIR:-$HOME}/.zprofile ;;
        fish) config=${XDG_CONFIG_HOME:-$HOME/.config}
            case $config in /*) ;; *) config=$HOME/.config ;; esac
            path_file=$config/fish/conf.d/opencode-mcp.fish; path_kind=fish ;;
        *) refuse "Unsupported shell for --add-to-path: ${SHELL##*/}." ;;
    esac
    check_value --add-to-path "$path_file"
    parent=$(absolute "$(dirname "$path_file")") || refuse "PATH ownership is ambiguous: $path_file."
    path_file=$parent/$(basename "$path_file")
    case $install in *:*) refuse "PATH ownership is ambiguous: $path_file." ;; esac
    if [ -L "$path_file" ] || { [ -e "$path_file" ] && { [ "$path_kind" = fish ] || [ ! -f "$path_file" ]; }; } ||
        grep -Fqs -e "# >>> opencode-mcp $data >>>" "$path_file"; then refuse "PATH ownership is ambiguous: $path_file."; fi
    if [ "$path_kind" = fish ]; then
        quoted=$(printf '%s' "$install" | sed "s/\\\\/\\\\\\\\/g; s/'/\\\\'/g")
        block="if not contains -- '$quoted' \$PATH; set -gx PATH '$quoted' \$PATH; end"
    else
        [ -e "$path_file" ] || path_kind=1
        quoted=$(printf '%s' "$install" | sed "s/'/'\\\\''/g")
        block="# >>> opencode-mcp $data >>>
export PATH='$quoted':\"\$PATH\"
# <<< opencode-mcp $data <<<"
    fi
    case :$PATH: in *:"$install":*) ;; *) path_changed=1 ;; esac
}
# The record comes first: a record without its block is harmless, a block without its record would stay forever.
add_block() {
    printf '%s\n%s\n%s\n' "$path_file" "$path_kind" "$block" > "$data/path.record" && mkdir -p "$(dirname "$path_file")" || return 1
    path_temp=$(mktemp "$(dirname "$path_file")/.opencode-mcp-XXXXXX") || return 1
    if [ -f "$path_file" ]; then cp -p "$path_file" "$path_temp" || return 1; fi
    if [ -n "$(tail -c 1 "$path_temp")" ]; then printf '\n' >> "$path_temp" || return 1; fi
    printf '%s\n' "$block" >> "$path_temp" && mv -f "$path_temp" "$path_file"
}
remove_block() {
    if [ "$path_kind" = fish ]; then rm "$path_file"; return; fi
    path_temp=$(mktemp "$(dirname "$path_file")/.opencode-mcp-XXXXXX") && cp -p "$path_file" "$path_temp" || return 1
    { [ "$first" = 1 ] || head -n "$((first - 1))" "$path_file"; tail -n "+$((first + 3))" "$path_file"; } > "$path_temp" || return 1
    if [ "$path_kind" = 1 ] && [ ! -s "$path_temp" ]; then rm "$path_file"; else mv -f "$path_temp" "$path_file"; fi
}
# The owner record goes last, so that the next run can finish a removal that was stopped.
remove_all() {
    rm -rf "$data/versions" && rm -rf "$data" || return 1
    if [ "$bin_created" = 1 ] && [ -d "$install" ] && [ -z "$(ls -A "$install")" ]; then rmdir "$install"; fi
}
# Leaves the installed version and our records, whatever this run or a stopped one left beside them.
tidy() {
    for item in "$data"/* "$data"/versions/*; do
        case $item in "$data/owner"|"$data/path.record"|"$data/versions"|"$active") ;; *) rm -rf "$item" || return 1 ;; esac
    done
}
finish() {
    result=$?
    trap '' HUP INT TERM
    trap - 0
    if ! { rm -f "$install/.opencode-mcp.new" ${path_temp:+"$path_temp"} &&
        if [ "$owned" = 1 ] || [ -n "$active" ]; then tidy; else remove_all; fi; } 2>/dev/null; then
        message "Cleanup failed; retained owned directory: $data." >&2; [ "$result" -ne 0 ] || result=1
    fi
    exit "$result"
}
fetch() {
    url=https://github.com/opencode-dotnet/opencode-mcp/releases/download/v$version/$1
    if [ -n "$source" ]; then cat "$source/$1"
    elif command -v curl >/dev/null; then curl -fsSL "$url"
    else wget -qO- "$url"
    fi 2>/dev/null
}
installer() {
OPENCODE_MCP_RELEASE_VERSION='0.1.0-preview.5'
    LC_ALL=C; export LC_ALL
    version=$OPENCODE_MCP_RELEASE_VERSION
    install=${XDG_BIN_HOME:-$HOME/.local/bin}
    case $install in /*) ;; *) install=$HOME/.local/bin ;; esac
    data=${XDG_DATA_HOME:-$HOME/.local/share}
    case $data in /*) ;; *) data=$HOME/.local/share ;; esac
    data=$data/opencode-mcp
    source=; add_path=0; uninstall=0; seen=' '; install_given=0
    while [ "$#" -gt 0 ]; do
        option=$1; shift
        case $option in --version|--install-dir|--data-dir|--asset-dir|--add-to-path|--uninstall) ;; *) refuse "Unknown option: $option." ;; esac
        case $seen in *" $option "*) refuse "Option may be specified only once: $option." ;; esac
        seen="$seen$option "
        case $option in
            --add-to-path) add_path=1; continue ;;
            --uninstall) uninstall=1; continue ;;
        esac
        check_value "$option" "${1-}"
        case $option in
            --version) version=$1 ;;
            --install-dir) install=$1; install_given=1 ;;
            --data-dir) data=$1 ;;
            --asset-dir) source=$1 ;;
        esac
        shift
    done
    if [ "$uninstall" = 1 ]; then
        case $seen in *' --version '*|*' --asset-dir '*|*' --add-to-path '*) refuse 'Uninstall accepts only the installation directory.' ;; esac
    fi
    check_value --install-dir "$install"
    check_value --data-dir "$data"
    number='(0|[1-9][0-9]*)'; word='(0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)'
    printf '%s\n' "$version" | grep -Eq "^$number\.$number\.$number(-$word(\.$word)*)?(\+[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?\$" ||
        refuse 'Version must be an exact SemVer 2.0.0 value without a leading v.'

    os=$(uname -s); arch=$(uname -m)
    [ "$(getconf LONG_BIT 2>/dev/null)" = 64 ] || refuse 'A 64-bit operating system and shell process are required.'
    case $os in
        Linux) if getconf GNU_LIBC_VERSION >/dev/null 2>&1; then prefix=linux
            elif ldd --version 2>&1 | grep -q musl; then prefix=linux-musl
            else refuse 'Linux requires glibc or musl.'; fi
            tools=sha256sum ;;
        Darwin) if [ "$(sysctl -n hw.optional.arm64 2>/dev/null)" = 1 ]; then arch=arm64; fi
            prefix=osx; tools=shasum ;;
        *) refuse "Unsupported platform: $os/$arch." ;;
    esac
    case $arch in x86_64) rid=$prefix-x64 ;; arm64|aarch64) rid=$prefix-arm64 ;; *) refuse "Unsupported platform: $os/$arch." ;; esac
    if [ "$uninstall" = 1 ]; then tools=; else tools="$tools tar"; [ -n "$source" ] || command -v wget >/dev/null 2>&1 || tools="$tools curl"; fi
    for tool in $tools grep sed cut tail head cat ls dirname basename readlink mktemp mkdir rm rmdir mv cp ln; do
        command -v "$tool" >/dev/null 2>&1 || refuse "Required command is unavailable: $tool."
    done

    install=$(absolute "$install") || refuse "Install collision: $install."
    data=$(absolute "$data") || refuse "Install collision: $data."
    link=$install/opencode-mcp
    case $data/ in "$install/"*) refuse "Install collision: $data." ;; esac
    case $install/ in "$data/"*) refuse "Install collision: $install." ;; esac
    read_owner
    if [ "$uninstall" = 1 ] && [ "$owned" = 0 ]; then message "No owned installation: $install"; return 0; fi
    read_link
    find_block
    path_temp=
    if [ "$uninstall" = 1 ]; then
        trap 'rm -f ${path_temp:+"$path_temp"}' 0
        phase=path; if [ "$path_owned" = 1 ]; then try remove_block; fi
        phase=uninstall; try rm -f "$link"
        phase=cleanup; try remove_all
        message "Uninstalled opencode-mcp: $install"; return 0
    fi
    resolved=$(command -v opencode-mcp 2>/dev/null) || resolved=
    if [ -n "$resolved" ]; then
        parent=$(absolute "$(dirname "$resolved")") || refuse "Install collision: $resolved."
        [ "$parent/opencode-mcp" = "$link" ] || refuse "Install collision: $resolved."
    fi
    prepare_path

    archive=opencode-mcp-$version-$rid.tar.gz
    phase=download
    checksums=$(fetch SHA256SUMS) || failed
    entry=$(printf '%s\n' "$checksums" | grep -F -e "  $archive")
    hash=${entry%"  $archive"}
    case $hash in *[!0-9a-f]*) hash= ;; esac
    [ "${#hash}" = 64 ] || refuse "Invalid checksum entry: $archive."
    trap finish 0
    trap 'exit 129' HUP
    trap 'exit 130' INT
    trap 'exit 143' TERM
    result=Installed
    if [ -x "$active/opencode-mcp" ] && [ "$(cat "$active/.installed" 2>/dev/null)" = "$entry" ]; then result='Already installed'
    else
        phase=staging
        try mkdir -p "$install" "$data"
        if [ "$owned" = 0 ]; then printf 'opencode-mcp\n%s\n%s\n%s\n' "$data" "$link" "$bin_created" > "$data/owner" || failed; fi
        try mkdir -p "$data/versions"
        work=$(mktemp -d "$data/staging-XXXXXX" 2>/dev/null) || failed
        phase=download
        fetch "$archive" > "$work/$archive" || failed
        [ "$(digest "$work/$archive")" = "$hash" ] || refuse "SHA-256 mismatch: $archive."
        phase=staging
        try mkdir "$work/payload"
        try tar -xzpf "$work/$archive" -C "$work/payload"
        [ -f "$work/payload/opencode-mcp" ] && [ -x "$work/payload/opencode-mcp" ] || failed
        printf '%s\n' "$entry" > "$work/payload/.installed" || failed
        phase=activation
        final=$data/versions/$version-$rid
        # The running version is never touched, also not when a release was built again under the same version.
        if [ "$final" = "$active" ]; then final=$final.$$; fi
        try rm -rf "$final"
        try mv "$work/payload" "$final"
        read_link
        try rm -f "$install/.opencode-mcp.new"
        try ln -s "$final/opencode-mcp" "$install/.opencode-mcp.new"
        try mv -f "$install/.opencode-mcp.new" "$link"
        active=$final
    fi
    message "$result $version ($rid): $link"
    if [ "$path_changed" = 0 ]; then message 'PATH unchanged.'
    elif add_block 2>/dev/null; then message 'PATH updated for future login sessions.'
    else rm -f "$data/path.record"; message "The server is installed, but PATH could not be changed: $path_file." >&2; exit 1
    fi
}
installer "$@"
