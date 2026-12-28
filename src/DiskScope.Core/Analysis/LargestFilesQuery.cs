using DiskScope.Core.Model;

namespace DiskScope.Core.Analysis;

/// <param name="Count">How many files to find at most.</param>
/// <param name="NamePattern">
/// Only files with this in their name; with * or ? the whole name has to match, such as *.mp4. Empty for all.
/// </param>
/// <param name="Folder">Only files below this folder.</param>
public sealed record LargestFilesQuery(int Count, string NamePattern = "", int Folder = FileSystemTree.Root);
