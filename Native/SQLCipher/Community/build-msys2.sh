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
    copy_dependencies "$OUTPUT_DIR/$dependency"
  done < <(objdump -p "$image" | awk '/DLL Name:/ { print $3 }')
}

copy_dependencies "$OUTPUT_DIR/sqlcipher.dll"

if ! objdump -p "$OUTPUT_DIR/sqlcipher.dll" | grep -q 'sqlite3_open_v2'; then
  echo "Built DLL does not export sqlite3_open_v2." >&2
  exit 1
fi

cp "$SOURCE_DIR/LICENSE.txt" "$OUTPUT_DIR/SQLCIPHER-LICENSE.txt"
curl --fail --location --silent --show-error https://www.apache.org/licenses/LICENSE-2.0.txt -o "$OUTPUT_DIR/OPENSSL-APACHE-2.0.txt"

{
  echo "SQLCipher: $SQLCIPHER_TAG"
  echo "SQLCipher commit: $actual_commit"
  echo "Build compiler: $(gcc --version | head -n 1)"
  echo "OpenSSL package: $(pacman -Q mingw-w64-ucrt-x86_64-openssl)"
  echo "OpenSSL version: $(pkg-config --modversion openssl)"
  echo "Target: Windows x64 / UCRT64"
  echo "Configuration: Community Edition source, SQLITE_HAS_CODEC, TEMP_STORE=2, OpenSSL crypto provider"
  echo "The SQLCipher and OpenSSL license/notice files are included in this directory."
} > "$OUTPUT_DIR/BUILD-METADATA.txt"

echo "SQLCipher Community Edition built and staged at $OUTPUT_DIR"
ls -lh "$OUTPUT_DIR"
