#!/usr/bin/env bash
# Makes ntfs.img.br, a small NTFS volume written by a real NTFS driver. What that driver cannot write (files that are
# only in the cloud, damaged records, a table in thousands of pieces) is tested with NtfsVolumeBuilder instead.
# Needs root, FUSE, ntfs-3g, attr, python3 and brotli. Run from anywhere:  sudo tests/DiskScope.Core.Tests/Fixtures/make-ntfs-image.sh
# MasterFileTableScannerTests knows what is on it: change both together.
set -euo pipefail

target="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/ntfs.img.br"
work="$(mktemp -d)"
image="$work/ntfs.img"
volume="$work/volume"
mkdir "$volume"
trap 'cd /; umount "$volume" 2>/dev/null || true; rm -rf "$work"' EXIT

truncate -s 8M "$image"
mkntfs -q -F -c 4096 -L TEST "$image" 2>/dev/null
ntfs-3g -o streams_interface=xattr "$image" "$volume"
cd "$volume"

mkdir -p "Documents/Projects" "Pictures/Summer 🌞" "Empty"
printf 'hello' > Documents/note.txt                                        # so small that it lies in its record
head -c 100000 < <(yes 'quarterly report') > Documents/report.pdf
head -c 30000 < <(yes 'not a picture') > "Pictures/Summer 🌞/Übung ß 写真.jpg"
: > Empty/zero.bin
truncate -s 5000000 Documents/sparse.dat                                   # larger than the space it takes
ln Documents/report.pdf "Pictures/hard link.pdf"                           # one file with two names
setfattr -n user.stream -v "an alternate data stream" Documents/note.txt   # must not count as its size
touch -d '2024-02-29 12:34:56 UTC' Documents/report.pdf

# So many names that they do not fit into the record of the file
for i in $(seq 1 60); do ln Documents/note.txt "Documents/Projects/link number $i with a long name.txt"; done

# A Master File Table in dozens of pieces: fill the volume, free every other file, then create files that are so small
# that only their records take space. The table has to grow into the gaps.
python3 - <<'PY'
import errno, os

def write(path, data):
    with open(path, "wb") as file:
        file.write(data)

os.mkdir("Filler")
count = 0
try:
    while True:
        write(f"Filler/{count}", b"x" * 4096)
        count += 1
except OSError as error:
    if error.errno != errno.ENOSPC: raise
for i in range(count + 1):
    if i % 2 == 0 and os.path.exists(f"Filler/{i}"): os.remove(f"Filler/{i}")
os.mkdir("Tiny")
for i in range(1500): write(f"Tiny/{i}.txt", str(i).encode())
for i in range(count + 1):
    if os.path.exists(f"Filler/{i}"): os.remove(f"Filler/{i}")
os.rmdir("Filler")
PY

cd /
umount "$volume"
brotli -q 11 -w 24 -f -o "$target" "$image"
ls -l "$target"
