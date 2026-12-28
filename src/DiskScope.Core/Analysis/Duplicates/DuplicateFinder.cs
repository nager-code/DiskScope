using System.Collections.Concurrent;
using System.Diagnostics;
using DiskScope.Core.Model;
using DiskScope.Core.Platform;

namespace DiskScope.Core.Analysis.Duplicates;

/// <summary>
/// Finds duplicates in four steps, each of which leaves fewer files for the next, more expensive one:
/// files of the same size (known from the scan), of these the ones that start and end the same, of the large ones
/// among these the ones that are the same at a few places in between, and of all that is left the ones that are the
/// same as a whole.
/// </summary>
public sealed class DuplicateFinder(IFileFingerprinter fingerprinter, IDriveTraits drives) : IDuplicateFinder
{
    private static readonly int ThreadCount = Math.Clamp(Environment.ProcessorCount, 2, 8);

    public Task<DuplicateResult> FindAsync(FileSystemTree tree, long minimumSize, DuplicateProgress progress, CancellationToken cancellationToken) =>
        Task.Run(() => Find(tree, minimumSize, progress, cancellationToken), cancellationToken);

    private DuplicateResult Find(FileSystemTree tree, long minimumSize, DuplicateProgress progress, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var unreadable = 0;

        // A hard disk reads one file after the other faster than several at once: its head would jump between them
        var threads = drives.HasSeekPenalty(tree.RootPath) ? 1 : ThreadCount;

        var candidates = FindSameSize(tree, minimumSize);
        progress.Start(DuplicateStage.Sampling, candidates.Length);
        Process(candidates, threads, cancellationToken, (ref Candidate candidate) =>
        {
            if (fingerprinter.ReadSample(tree.GetFilePath(candidate.File), candidate.Size) is { } sample)
            {
                candidate.Hash = sample.Hash;
                candidate.Identity = sample.Identity;
                candidate.IsRead = true;
            }
            else
            {
                Interlocked.Increment(ref unreadable);
            }
            progress.Add(1);
        });

        var groups = GroupByHash(candidates).Select(WithoutHardLinks).Where(g => g.Length > 1).ToList();
        var complete = groups.Where(g => g[0].Size <= fingerprinter.SampleLength).ToList();
        var remaining = groups.Where(g => g[0].Size > fingerprinter.SampleLength).SelectMany(g => g).ToArray();

        // In the order of the tree again, as for the samples
        var large = remaining.Where(c => c.Size >= fingerprinter.ProbedFrom).OrderBy(c => c.File).ToArray();
        progress.Start(DuplicateStage.Probing, large.Length);
        Process(large, threads, cancellationToken, (ref Candidate candidate) =>
        {
            var probes = fingerprinter.ReadProbes(tree.GetFilePath(candidate.File), candidate.Size);
            // Alike are those with the same sample and the same probes. Only the whole file decides in the end, so
            // it does no harm if two different pairs give the same number here.
            candidate.Hash = unchecked(candidate.Hash * 0x9E37_79B9_7F4A_7C15UL + (probes ?? default));
            candidate.IsRead = probes is not null;
            if (probes is null) Interlocked.Increment(ref unreadable);
            progress.Add(1);
        });

        // Large files first, so that no thread is left alone with one at the end
        remaining = remaining.Where(c => c.Size < fingerprinter.ProbedFrom).Concat(GroupByHash(large).SelectMany(g => g))
            .OrderByDescending(c => c.Size).ThenBy(c => c.File).ToArray();
        progress.Start(DuplicateStage.Comparing, remaining.Sum(c => c.Size));
        Process(remaining, threads, cancellationToken, (ref Candidate candidate) =>
        {
            var hash = fingerprinter.ReadAll(tree.GetFilePath(candidate.File), candidate.Size, progress.Add, cancellationToken);
            candidate.Hash = hash ?? default;
            candidate.IsRead = hash is not null;
            if (hash is null) Interlocked.Increment(ref unreadable);
        });
        complete.AddRange(GroupByHash(remaining));

        var result = complete
            .Select(g => new DuplicateGroup(g[0].Size, Array.ConvertAll(g, c => c.File)))
            .OrderByDescending(g => g.WastedSize)
            .ThenBy(g => g.Files[0])
            .ToList();
        return new DuplicateResult(result, unreadable, watch.Elapsed);
    }

    /// <summary>The files that have the same size as another one, in the order they are stored in the tree.</summary>
    private static Candidate[] FindSameSize(FileSystemTree tree, long minimumSize)
    {
        var files = tree.Files;
        minimumSize = Math.Max(1, minimumSize);

        var count = 0;
        foreach (ref readonly var file in files)
        {
            if (file.Size >= minimumSize) count++;
        }
        var sizes = new long[count];
        var indexes = new int[count];
        count = 0;
        for (var i = 0; i < files.Length; i++)
        {
            if (files[i].Size < minimumSize) continue;
            sizes[count] = files[i].Size;
            indexes[count++] = i;
        }
        Array.Sort(sizes, indexes);

        var result = new List<Candidate>();
        for (var i = 0; i < sizes.Length; i++)
        {
            if ((i > 0 && sizes[i - 1] == sizes[i]) || (i + 1 < sizes.Length && sizes[i + 1] == sizes[i]))
            {
                result.Add(new Candidate { File = indexes[i], Size = sizes[i] });
            }
        }
        // Folder by folder: files that were written together often lie next to each other on the drive
        result.Sort((a, b) => a.File.CompareTo(b.File));
        return [.. result];
    }

    private delegate void CandidateAction(ref Candidate candidate);

    private static void Process(Candidate[] candidates, int threads, CancellationToken cancellationToken, CandidateAction action)
    {
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = threads };
        // One at a time: the files differ too much in size to be dealt out in advance
        var next = Partitioner.Create(Enumerable.Range(0, candidates.Length), EnumerablePartitionerOptions.NoBuffering);
        Parallel.ForEach(next, options, i => action(ref candidates[i]));
    }

    /// <summary>The files with the same size and hash, where there are at least two.</summary>
    private static IEnumerable<Candidate[]> GroupByHash(Candidate[] candidates)
    {
        var sorted = Array.FindAll(candidates, c => c.IsRead);
        Array.Sort(sorted, (a, b) =>
        {
            var order = a.Size.CompareTo(b.Size);
            if (order == 0) order = a.Hash.CompareTo(b.Hash);
            return order != 0 ? order : a.File.CompareTo(b.File);
        });
        for (int start = 0, end; start < sorted.Length; start = end)
        {
            end = start + 1;
            while (end < sorted.Length && sorted[end].Size == sorted[start].Size && sorted[end].Hash == sorted[start].Hash) end++;
            if (end - start > 1) yield return sorted[start..end];
        }
    }

    /// <summary>Keeps one name of each file.</summary>
    private static Candidate[] WithoutHardLinks(Candidate[] group)
    {
        var seen = new HashSet<FileIdentity>();
        return Array.FindAll(group, c => c.Identity is not { } identity || seen.Add(identity));
    }

    private struct Candidate
    {
        public int File;
        public long Size;
        public UInt128 Hash;
        public FileIdentity? Identity;
        public bool IsRead;
    }
}
