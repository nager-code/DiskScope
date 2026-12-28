# DiskScope

Desktop app that shows what fills a drive: **how many files are in which folder**, the **largest files** and the
**duplicates**. On Windows it reads the file table of an NTFS drive directly, the way WizTree does, instead of asking
for one folder after the other. It runs on Windows and Linux.

- **Files per folder**: a tree with the number of files, directly inside and including all subfolders, the number of
  subfolders, the size and the share. Sorted by any of them.
- **Largest files**: the 1,000 files of the drive or of one folder that take the most space, with a filter by name
  (`*.mp4`)
- **Duplicates**: files with the same content, whatever their names are, and the space they take
- **Read-only**: DiskScope never changes, moves or deletes anything. It shows files in the file manager; what happens
  to them there is up to you.
- Light and dark theme

![The files per folder](docs/screenshots/folders.png)

| Largest files | Duplicates |
|---------------|------------|
| ![The largest files](docs/screenshots/largest.png) | ![Duplicates in groups](docs/screenshots/duplicates.png) |

<details><summary>Dark theme</summary>

![The files per folder in the dark theme](docs/screenshots/folders-dark.png)

</details>

## Usage

1. Choose a drive on the left, or add a folder with **+ Folder**, and press **Scan now**. A path as argument is scanned
   right away: `DiskScope C:\Users`.
2. **Files per folder** opens with a click on the arrow, a double click or the arrow keys. A click on a column header
   sorts, a second click reverses. The menu of a folder (right click) leads to its largest files.
   Drag a column header to move the column, or the line between two headers to change a width. **Reset columns** in the
   menu of the header (right click) brings back the usual order.
3. **Duplicates** are searched when you ask for it, as this has to read files. The smallest size to look at can be
   chosen; the default is 1 MB.

The added folders, the theme, the columns and the smallest size for duplicates are kept in
`%APPDATA%\DiskScope\settings.json` (Linux: `~/.config/DiskScope/settings.json`). The results of a scan are kept in
memory only.

## Speed

There are two ways to scan. DiskScope takes the first one that works:

| | File table | Folders |
|---|---|---|
| Reads | the Master File Table (MFT) in one go | one folder after the other, on all processor cores |
| Works for | whole NTFS drives, on Windows **as administrator** | everything else: single folders, other file systems, no administrator rights |
| Folders without access | included | shown with *No access* instead of a size, and marked in the folders above them |
| Sizes | space on the drive | space on the drive on Linux, size of the contents on Windows |

Windows only gives administrators access to the file table. Without these rights, DiskScope offers to restart as
administrator; it also works without. If the file table cannot be read although it should, the folders are scanned
instead, and the results say why (*Not from the file table*).

The time for the file table is the time the drive needs to deliver it, about 1 KB per file. Measured on virtual machines
with 4 cores:

| | Files | File table | Folders |
|---|---|---|---|
| Windows, system drive with 120 to 300 MB/s, nothing in the file cache | 1,235,000 | 4 to 12 s | stopped after 120 s |
| Linux, everything in the file cache | 200,000 | 0.06 s | |
| Linux, everything in the file cache | 1,000,000 | | 0.6 s (`du`: 1.7 s) |

A million files take about 80 MB of memory. With the 1,235,000 files above, the whole app took 330 MB.

**Duplicates** are found in four steps, each only for the files that are left over from the one before: the same size,
the same 16 KB at the start and at the end, for files from 4 MB on the same 16 KB at eight places in between, and the
same checksum (XXH128) of the whole content. The step in between saves reading large files that only start and end the
same, such as images of disks. A hard disk reads one file after the other, any other drive several at the same time.

## Good to know

- Sizes are the **space on the drive** where the scan knows it: from the file table, and on Linux. Compressed files and
  files with holes count with what they really take, folders include the space of their own list of entries, and the
  total of a drive is close to what the system shows as used. The largest files show the size of the contents next
  to it.
- A file with several names (hard links) then takes its space once: for the name that is closest to the scanned folder.
  The other names are shown with 0 bytes on the drive. `C:\Windows` no longer looks larger than it is. Hard links are
  no duplicates, as removing one frees nothing.
- A scan of folders on Windows only knows the size of the contents. It shows that instead, and counts a file with
  several names once for each of them, as the Windows Explorer does.
- Files that are only in the cloud (OneDrive) count with 0 bytes and are never opened, so nothing is downloaded.
- The list of drives and their free space is read again whenever the window comes to the front.
- Links to other folders are shown as *Link* and not followed, and a scan stays on its drive.
- The file table on the drive can be a few seconds behind: Windows writes changes with a delay.

## Installation

The packages of a [release](../../releases) contain everything, .NET does not have to be installed. The app is a single
file of about 23 MB:

- **Windows**: unpack `DiskScope-<version>-win-x64.zip` and start `DiskScope.exe`. The app is not signed, unless a
  certificate is set up (see [Releases](#releases)); SmartScreen then warns at the first start.
- **Linux**: unpack `DiskScope-<version>-linux-x64.tar.gz` and start `DiskScope`.

## Development

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project src/DiskScope                # Start the app
dotnet run --project tests/DiskScope.Core.Tests   # Tests of the scanners and the analysis
dotnet run --project tests/DiskScope.Tests        # Tests of the view models
build/publish.sh                                  # Packages for Linux and Windows in publish/
```

The packages are trimmed: code that is never used is left out. This cannot see what is only used through reflection. The
build warns about such code, and in CI a warning is an error.

### Structure

| Project | Content |
|---------|---------|
| `src/DiskScope.Core` | Scanners, analysis and access to the platform; knows nothing about the user interface |
| `src/DiskScope` | The app: Avalonia, MVVM with the CommunityToolkit |
| `tests/` | One test project for each of them |

How the SOLID principles show in the code:

- **Single responsibility**: a scanner only builds the `FileSystemTree`. Everything shown is worked out from that tree by
  `FolderSorter`, `LargestFilesFinder` and `DuplicateFinder`, which know nothing about drives or each other.
- **Open/closed**: a new way to scan is a new `IFileSystemScanner` in the list of the `ScanService`; nothing else changes.
- **Liskov substitution**: both scanners give the same folders, files and sizes of contents for the same drive. The
  tests compare them file by file.
- **Interface segregation**: small interfaces with one purpose, such as `IVolumeReader`, `IFileIdentityReader`,
  `IDriveTraits`, `IElevationService`.
- **Dependency inversion**: classes get interfaces in their constructor. `CompositionRoot` is the only place that knows
  which class stands behind them.

What makes it fast: a file is a small struct in one large array, not an object, and all names are in shared blocks of
characters. Folders are stored so that a parent always comes before its children, which makes the totals of all folders one
pass over an array. The lists of the app only create the rows on the screen.

### Tests

The reader of the file table is tested with a volume written by a real NTFS driver (`Fixtures/ntfs.img.br`), with
volumes built in memory for rare cases, and with damaged ones. On Windows with administrator rights, as in CI, the tests
also read the system drive and compare the result with a scan of the folders.

### Releases

A tag such as `v1.2.0` makes CI build the packages with that version and publish them as a GitHub release. The text comes
from `docs/releases/v1.2.0.md` if it exists, otherwise GitHub writes it. The Windows app is signed if the repository has
the secrets `WINDOWS_SIGN_PFX_BASE64` (certificate as Base64 `.pfx`) and `WINDOWS_SIGN_PFX_PASSWORD`.

## License

[MIT](LICENSE)
