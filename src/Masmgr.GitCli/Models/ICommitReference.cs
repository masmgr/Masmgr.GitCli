namespace Masmgr.GitCli.Models
{
    /// <summary>A commit identified by its full object ID.</summary>
    public interface ICommitReference
    {
        /// <summary>Gets the full hexadecimal object ID.</summary>
        string Sha { get; }
    }
}
