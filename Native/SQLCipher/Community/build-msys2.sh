#!/usr/bin/env bash
set -euo pipefail

SQLCIPHER_TAG="v4.21.0"
SQLCIPHER_COMMIT="367f8d64f4252a7c1dd478a56ebe4b31c66b1867"
WORK_ROOT="${RUNNER_TEMP:-/tmp}/psychiatric-clinic-sqlcipher"
SOURCE_DIR="$WORK_ROOT/source"
PREFIX="$WORK_ROOT/install"
OUTPUT_DIR="${GITHUB_WORKSPACE:?GITHUB_WORKSPACE is required}/Native/SQLCipher/Community/win-x64"

rm -rf "$WORK_ROOT" "$OUTPUT_DIR"
mkdir -p "$WORK_ROOT" "$OUTPUT_DIR"
mkdir -p "$OUTPUT_DIR/THIRD_PARTY_LICENSES/NuGet" "$OUTPUT_DIR/THIRD_PARTY_LICENSES/OpenSSL" "$OUTPUT_DIR/THIRD_PARTY_LICENSES/DotNet"
cp "$GITHUB_WORKSPACE/docs/licenses/MIT.txt" "$OUTPUT_DIR/THIRD_PARTY_LICENSES/NuGet/MIT.txt"
cp "$GITHUB_WORKSPACE/docs/licenses/Apache-2.0.txt" "$OUTPUT_DIR/THIRD_PARTY_LICENSES/NuGet/Apache-2.0.txt"
cp "$GITHUB_WORKSPACE/docs/licenses/MIT.txt" "$OUTPUT_DIR/THIRD_PARTY_LICENSES/DotNet/MIT.txt"
DEPENDENCIES_FILE="$OUTPUT_DIR/NATIVE-DEPENDENCIES.tsv"
printf 'File\tPackage\tVersion\tLicenses\tURL\n' > "$DEPENDENCIES_FILE"

record_runtime_dependency() {
  local filename="$1"
  local package="$2"
  local package_info version licenses url license_path license_name
  package_info="$(pacman -Qi "$package" 2>/dev/null || true)"
  version="$(printf '%s\n' "$package_info" | awk -F ': ' '/^Version[[:space:]]*:/ { print $2; exit }')"
  licenses="$(printf '%s\n' "$package_info" | awk -F ': ' '/^Licenses[[:space:]]*:/ { print $2; exit }')"
  url="$(printf '%s\n' "$package_info" | awk -F ': ' '/^URL[[:space:]]*:/ { print $2; exit }')"
  [[ -n "$version" ]] || version="UNKNOWN"
  [[ -n "$licenses" ]] || licenses="UNKNOWN"
  [[ -n "$url" ]] || url="UNKNOWN"

  if [[ -n "${LICENSE_COPIED[$package]:-}" ]]; then
    :
  else
    mkdir -p "$OUTPUT_DIR/THIRD_PARTY_LICENSES/$package"
    while IFS= read -r license_path; do
      [[ -f "$license_path" ]] || continue
      license_name="$(basename "$license_path")"
      cp "$license_path" "$OUTPUT_DIR/THIRD_PARTY_LICENSES/$package/$license_name"
    done < <(pacman -Qlq "$package" 2>/dev/null | grep '/share/licenses/' || true)
    LICENSE_COPIED["$package"]=1
  fi

  printf '%s\t%s\t%s\t%s\t%s\n' "$filename" "$package" "$version" "$licenses" "$url" >> "$DEPENDENCIES_FILE"
}

declare -A LICENSE_COPIED=()


git clone --depth 1 --branch "$SQLCIPHER_TAG" https://github.com/sqlcipher/sqlcipher.git "$SOURCE_DIR"
actual_commit="$(git -C "$SOURCE_DIR" rev-parse HEAD)"
if [[ "$actual_commit" != "$SQLCIPHER_COMMIT" ]]; then
  echo "Unexpected SQLCipher source commit: $actual_commit" >&2
  exit 1
fi

if [[ ! -f /ucrt64/lib/libcrypto.dll.a ]]; then
  echo "The OpenSSL static library was not found in the UCRT64 toolchain." >&2
  exit 1
fi

cd "$SOURCE_DIR"
export CFLAGS="-O2 -DSQLITE_HAS_CODEC -DSQLITE_TEMP_STORE=2 -DSQLITE_EXTRA_INIT=sqlcipher_extra_init -DSQLITE_EXTRA_INIT_MUTEXED=sqlcipher_extra_init -DSQLITE_EXTRA_SHUTDOWN=sqlcipher_extra_shutdown -DSQLITE_THREADSAFE=1"
export LDFLAGS="-static-libgcc -lcrypto -lws2_32 -ladvapi32 -lbcrypt -lcrypt32"
./configure --prefix="$PREFIX" --with-tempstore=yes --enable-shared --disable-static --enable-fts5
make -j2
make install

native_dll="$(find "$PREFIX" -type f -iname '*.dll' -print | grep -Ei '(sqlite|sqlcipher).*\.dll$' | head -n 1 || true)"
if [[ -z "$native_dll" ]]; then
  echo "SQLCipher build did not produce a native SQLite-compatible DLL." >&2
  find "$PREFIX" -type f -maxdepth 4 -print
  exit 1
fi

cp "$native_dll" "$OUTPUT_DIR/sqlcipher.dll"

# Copy non-Windows runtime dependencies recursively. System DLLs are provided by Windows.
copy_dependencies() {
  local image="$1"
  while IFS= read -r dependency; do
    [[ -z "$dependency" ]] && continue
    local lower="${dependency,,}"
    case "$lower" in
      api-ms-win-*|ext-ms-win-*|kernel32.dll|kernelbase.dll|ntdll.dll|user32.dll|gdi32.dll|advapi32.dll|bcrypt.dll|crypt32.dll|ws2_32.dll|ole32.dll|oleaut32.dll|shell32.dll|shlwapi.dll|comdlg32.dll|rpcrt4.dll|secur32.dll|version.dll|msvcrt.dll|ucrtbase.dll|vcruntime*.dll)
        continue
        ;;
    esac
    if [[ -f "$OUTPUT_DIR/$dependency" ]]; then
      continue
    fi
    if [[ ! -f "/ucrt64/bin/$dependency" ]]; then
      echo "Unresolved non-system dependency: $dependency (from $image)" >&2
      exit 1
    fi
    cp "/ucrt64/bin/$dependency" "$OUTPUT_DIR/$dependency"
    package_owner="$(pacman -Qoq "/ucrt64/bin/$dependency" 2>/dev/null | head -n 1 || true)"
    if [[ -z "$package_owner" ]]; then
      printf '%s\tUNKNOWN\tUNKNOWN\tUNKNOWN\tUNKNOWN\n' "$dependency" >> "$DEPENDENCIES_FILE"
    else
      record_runtime_dependency "$dependency" "$package_owner"
    fi
    copy_dependencies "$OUTPUT_DIR/$dependency"
  done < <(objdump -p "$image" | awk '/DLL Name:/ { print $3 }')
}

copy_dependencies "$OUTPUT_DIR/sqlcipher.dll"

if ! objdump -p "$OUTPUT_DIR/sqlcipher.dll" | grep -q 'sqlite3_open_v2'; then
  echo "Built DLL does not export sqlite3_open_v2." >&2
  exit 1
fi

cp "$SOURCE_DIR/LICENSE.txt" "$OUTPUT_DIR/SQLCIPHER-LICENSE.txt"
printf '%s\t%s\t%s\t%s\t%s\n' "sqlcipher.dll" "SQLCipher Community Edition" "$SQLCIPHER_TAG" "BSD-style; see SQLCIPHER-LICENSE.txt" "https://github.com/sqlcipher/sqlcipher" >> "$DEPENDENCIES_FILE"
curl --fail --location --silent --show-error https://www.apache.org/licenses/LICENSE-2.0.txt -o "$OUTPUT_DIR/OPENSSL-APACHE-2.0.txt"
cp "$OUTPUT_DIR/OPENSSL-APACHE-2.0.txt" "$OUTPUT_DIR/THIRD_PARTY_LICENSES/OpenSSL/Apache-2.0.txt"

{
  echo "SQLCipher: $SQLCIPHER_TAG"
  echo "SQLCipher commit: $actual_commit"
  echo "Build compiler: $(gcc --version | head -n 1)"
  echo "OpenSSL package: $(pacman -Q mingw-w64-ucrt-x86_64-openssl)"
  echo "OpenSSL version: $(pkg-config --modversion openssl)"
  echo "Target: Windows x64 / UCRT64"
  echo "Configuration: Community Edition source, SQLITE_HAS_CODEC, TEMP_STORE=2, OpenSSL crypto provider"
  echo "The SQLCipher and OpenSSL license/notice files are included in this directory."
  echo ""
  echo "Build toolchain package versions:"
  for package in base-devel git curl tcl perl mingw-w64-ucrt-x86_64-gcc mingw-w64-ucrt-x86_64-binutils mingw-w64-ucrt-x86_64-openssl mingw-w64-ucrt-x86_64-autotools; do
    pacman -Q "$package" 2>/dev/null || echo "$package UNKNOWN"
  done
} > "$OUTPUT_DIR/BUILD-METADATA.txt"

{
  echo "Build-time packages used by this CI native build (not all are redistributed):"
  for package in base-devel git curl tcl perl mingw-w64-ucrt-x86_64-gcc mingw-w64-ucrt-x86_64-binutils mingw-w64-ucrt-x86_64-openssl mingw-w64-ucrt-x86_64-autotools; do
    pacman -Q "$package" 2>/dev/null || echo "$package UNKNOWN"
  done
} > "$OUTPUT_DIR/BUILD-TOOLCHAIN.txt"

echo "SQLCipher Community Edition built and staged at $OUTPUT_DIR"
ls -lh "$OUTPUT_DIR"
