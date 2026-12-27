using System;
using Masmgr.GitCli;
using Masmgr.GitCli.Exceptions;
using Masmgr.GitCli.Options;

namespace ReleaseReport
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length != 3)
            {
                Console.Error.WriteLine("Usage: ReleaseReport <path> <from> <to>");
                return 2;
            }

            try
            {
                var repo = GitRepository.OpenFrom(args[0]);
                // Resolve both endpoints once so the log and diff use the same commits.
                var start = repo.Commits.ResolveId(args[1]);
                var end = repo.Commits.ResolveId(args[2]);
                if (start == null || end == null)
                {
                    Console.Error.WriteLine($"Unknown commit: {(start == null ? args[1] : args[2])}");
                    return 1;
                }

                var changes = repo.Diff.Compare(start, end, new DiffOptions
                {
                    RenameDetection = RenameDetectionMode.Renames
                });
                Console.WriteLine($"{start.ShortSha}..{end.ShortSha}  {changes.Files.Count} files, +{changes.TotalLinesAdded} -{changes.TotalLinesDeleted}");
                foreach (var file in changes.Files)
                {
                    var path = file.OldPath == null ? file.Path : $"{file.OldPath} -> {file.Path}";
                    var lines = file.IsBinary ? "binary" : $"+{file.LinesAdded} -{file.LinesDeleted}";
                    Console.WriteLine($"{file.Status}  {path}  {lines}");
                }

                var summaries = repo.Commits.QuerySummaries(new LogOptions
                {
                    ExcludeReachableFrom = start.Sha,
                    IncludeReachableFrom = end.Sha,
                    MaxCount = 20
                });
                Console.WriteLine("Recent commits in range (up to 20)");
                foreach (var item in summaries)
                {
                    Console.WriteLine($"{item.Id.ShortSha} {item.Subject} ({item.AuthorName})");
                }

                return 0;
            }
            catch (Exception ex) when (ex is GitException || ex is ArgumentException)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
    }
}
