using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Masmgr.GitCli.Execution;
using Masmgr.GitCli.Internal;
using Masmgr.GitCli.Models;
using Masmgr.GitCli.Options;
using Masmgr.GitCli.Parsers;

namespace Masmgr.GitCli.Operations
{
    /// <summary>
    /// Operations for listing, creating (lightweight and annotated), and deleting Git tags.
    /// </summary>
    public sealed class TagOperations
    {
        private readonly GitRepositoryContext _context;

        internal TagOperations(GitRepositoryContext context)
        {
            _context = context;
        }

        /// <summary>Lists all tags in the repository.</summary>
        public async Task<IReadOnlyList<Tag>> ListAsync(CancellationToken cancellationToken = default)
        {
            var result = await _context.QueryAsync(
                new[] { "for-each-ref", "--format=" + RefParser.TagWireFormat, "refs/tags" },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return RefParser.ParseTagWire(result.StandardOutput);
        }

        /// <summary>Synchronous wrapper for <see cref="ListAsync"/>.</summary>
        public IReadOnlyList<Tag> List() => SyncRunner.Run(() => ListAsync());

        /// <summary>Gets a single tag by name, or <see langword="null"/> if not found.</summary>
        public async Task<Tag?> GetAsync(string tagName, CancellationToken cancellationToken = default)
        {
            Guard.Operand(tagName, nameof(tagName), "Tag name cannot be empty.");

            var refPattern = tagName.StartsWith("refs/tags/", StringComparison.Ordinal)
                ? tagName
                : "refs/tags/" + tagName;

            var result = await _context.QueryAsync(
                new[] { "for-each-ref", "--format=" + RefParser.TagWireFormat, refPattern },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            var tags = RefParser.ParseTagWire(result.StandardOutput);
            return tags.FirstOrDefault(t => string.Equals(t.CanonicalName, refPattern, StringComparison.Ordinal));
        }

        /// <summary>Synchronous wrapper for <see cref="GetAsync"/>.</summary>
        public Tag? Get(string tagName) => SyncRunner.Run(() => GetAsync(tagName));

        /// <summary>Creates a lightweight tag pointing to the target commit (or <c>HEAD</c>).</summary>
        /// <exception cref="InvalidOperationException">No target was given and HEAD is unborn.</exception>
        public async Task<Tag> AddAsync(
            string tagName,
            TagOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(tagName, nameof(tagName), "Tag name cannot be empty.");

            return await AddCoreAsync(tagName, null, null, options, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Synchronous wrapper for <see cref="AddAsync"/>.</summary>
        public Tag Add(string tagName, TagOptions? options = null) =>
            SyncRunner.Run(() => AddAsync(tagName, options));

        /// <summary>Creates an annotated tag with a message and optional tagger signature.</summary>
        /// <exception cref="InvalidOperationException">No target was given and HEAD is unborn.</exception>
        public async Task<Tag> AddAnnotatedAsync(
            string tagName,
            string message,
            Signature? tagger = null,
            TagOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Guard.Operand(tagName, nameof(tagName), "Tag name cannot be empty.");
            Guard.NotNull(message, nameof(message));

            return await AddCoreAsync(tagName, message, tagger, options, cancellationToken).ConfigureAwait(false);
        }

        private async Task<Tag> AddCoreAsync(string tagName, string? message, Signature? tagger,
            TagOptions? options, CancellationToken cancellationToken)
        {
            var target = Guard.OptionalOperand(options?.Target, nameof(TagOptions.Target));
            var args = message == null
                ? new List<string> { "tag" }
                : new List<string> { "tag", "-a", "--cleanup=whitespace", "-F", "-" };
            if (options?.Force == true)
            {
                args.Add("-f");
            }
            args.Add(tagName);
            var env = SignatureEnvironment.Create(null, tagger);

            using var lease = await _context.AcquireExclusiveAsync(cancellationToken).ConfigureAwait(false);
            if (target == null)
            {
                var tip = await RevisionResolver.RequireHeadTipAsync(lease.Context, cancellationToken).ConfigureAwait(false);
                target = tip.Sha;
            }
            args.Add(target);
            await lease.Context.RunExclusiveAsync(
                args,
                standardInput: message,
                environmentVariables: env,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await new TagOperations(lease.Context).FindTagOrThrowAsync(tagName, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Synchronous wrapper for <see cref="AddAnnotatedAsync"/>.</summary>
        public Tag AddAnnotated(string tagName, string message, Signature? tagger = null, TagOptions? options = null) =>
            SyncRunner.Run(() => AddAnnotatedAsync(tagName, message, tagger, options));

        /// <summary>Deletes a local tag (<c>git tag -d</c>).</summary>
        public Task RemoveAsync(string tagName, CancellationToken cancellationToken = default)
        {
            Guard.Operand(tagName, nameof(tagName), "Tag name cannot be empty.");
            return _context.RunExclusiveAsync(new[] { "tag", "-d", tagName }, cancellationToken: cancellationToken);
        }

        /// <summary>Synchronous wrapper for <see cref="RemoveAsync"/>.</summary>
        public void Remove(string tagName) => SyncRunner.Run(() => RemoveAsync(tagName));

        private async Task<Tag> FindTagOrThrowAsync(string tagName, CancellationToken cancellationToken)
        {
            var tag = await GetAsync("refs/tags/" + tagName, cancellationToken).ConfigureAwait(false);
            return tag ?? throw new InvalidOperationException($"Tag '{tagName}' was created but could not be found.");
        }
    }
}
