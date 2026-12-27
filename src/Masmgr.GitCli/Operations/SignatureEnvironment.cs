using System;
using System.Collections.Generic;
using Masmgr.GitCli.Models;

namespace Masmgr.GitCli.Operations
{
    internal static class SignatureEnvironment
    {
        public static IReadOnlyDictionary<string, string?>? Create(Signature? author, Signature? committer)
        {
            if (author == null && committer == null)
            {
                return null;
            }

            var env = new Dictionary<string, string?>(StringComparer.Ordinal);
            if (author != null)
            {
                env["GIT_AUTHOR_NAME"] = author.Name;
                env["GIT_AUTHOR_EMAIL"] = author.Email;
                env["GIT_AUTHOR_DATE"] = author.When.ToString("O");
            }

            if (committer != null)
            {
                env["GIT_COMMITTER_NAME"] = committer.Name;
                env["GIT_COMMITTER_EMAIL"] = committer.Email;
                env["GIT_COMMITTER_DATE"] = committer.When.ToString("O");
            }

            return env;
        }
    }
}
