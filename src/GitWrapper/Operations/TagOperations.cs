using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GitWrapper.Execution;
using GitWrapper.Models;
using GitWrapper.Options;
using GitWrapper.Parsers;

namespace GitWrapper.Operations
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

        public async Task<IReadOnlyList<Tag>> ListAsync(CancellationToken cancellationToken = default)
        {
            var result = await _context.RunAsync(
                new[] { "for-each-ref", "--format=" + RefParser.TagFormat, "refs/tags" },
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return RefParser.ParseTags(result.StandardOutput);
        }

        public IReadOnlyList<Tag> List() => SyncRunner.Run(() => ListAsync());

        public async Task<Tag> AddAsync(
            string tagName,
            TagOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(tagName))
            {
                throw new ArgumentException("Tag name cannot be empty.", nameof(tagName));
            }

            options ??= new TagOptions();
            var args = new List<string> { "tag" };
            if (options.Force)
            {
                args.Add("-f");
            }

            args.Add(tagName);
            if (!string.IsNullOrWhiteSpace(options.Target))
            {
                args.Add(options.Target!);
            }

            await _context.RunAsync(args, cancellationToken: cancellationToken).ConfigureAwait(false);
            return await FindTagOrThrowAsync(tagName, cancellationToken).ConfigureAwait(false);
        }

        public Tag Add(string tagName, TagOptions? options = null) =>
            SyncRunner.Run(() => AddAsync(tagName, options));

        public async Task<Tag> AddAnnotatedAsync(
            string tagName,
            string message,
            Signature? tagger = null,
            TagOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(tagName))
            {
                throw new ArgumentException("Tag name cannot be empty.", nameof(tagName));
            }

            if (message == null)
            {
                throw new ArgumentNullException(nameof(message));
            }

            options ??= new TagOptions();
            var args = new List<string> { "tag", "-a", "-F", "-" };
            if (options.Force)
            {
                args.Add("-f");
            }

            args.Add(tagName);
            if (!string.IsNullOrWhiteSpace(options.Target))
            {
                args.Add(options.Target!);
            }

            var env = GitRepositoryContext.BuildSignatureEnv(null, tagger);

            await _context.RunAsync(
                args,
                standardInput: message,
                environmentVariables: env.Count > 0 ? env : null,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return await FindTagOrThrowAsync(tagName, cancellationToken).ConfigureAwait(false);
        }

        public Tag AddAnnotated(string tagName, string message, Signature? tagger = null, TagOptions? options = null) =>
            SyncRunner.Run(() => AddAnnotatedAsync(tagName, message, tagger, options));

        public Task RemoveAsync(string tagName, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(tagName))
            {
                throw new ArgumentException("Tag name cannot be empty.", nameof(tagName));
            }

            return _context.RunAsync(new[] { "tag", "-d", tagName }, cancellationToken: cancellationToken);
        }

        public void Remove(string tagName) => SyncRunner.Run(() => RemoveAsync(tagName));

        private async Task<Tag> FindTagOrThrowAsync(string tagName, CancellationToken cancellationToken)
        {
            var tags = await ListAsync(cancellationToken).ConfigureAwait(false);
            var tag = tags.FirstOrDefault(t => string.Equals(t.FriendlyName, tagName, StringComparison.Ordinal));
            return tag ?? throw new InvalidOperationException($"Tag '{tagName}' was created but could not be found.");
        }
    }
}
