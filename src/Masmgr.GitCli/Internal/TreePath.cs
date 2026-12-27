namespace Masmgr.GitCli.Internal
{
    // Git looks up the normalized path, but callers address results by their original spelling.
    internal readonly struct TreePath
    {
        internal TreePath(string path, string paramName)
        {
            Normalized = RepositoryPaths.NormalizeTreePath(path, paramName);
            Original = path;
        }

        internal string Original { get; }

        internal string Normalized { get; }

        internal string ToObjectSpec(string revision) => revision + ":" + Normalized;
    }
}
