using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Calcpad.Core
{
    public interface IS3Version
    {
        string Key { get; }
        string Id { get; }
        string BaseId { get; }
        int Version { get; }
        bool Latest { get; }
        string Type { get; }
        /// <summary>A module whose content is not what was submitted or approved.</summary>
        bool Altered { get; }
    }

    /// <summary>One entry of a bucket's change list.</summary>
    public sealed record S3Change(string Key, string Sha256, string Id, string BaseId, int Version, bool Latest,
        string LockedBy = null, string LockedAt = null, string Type = null, string State = null, bool Altered = false) : IS3Version;

    /// <summary>What a mirrored copy needs: nothing, a verified download, or a direct request for a key not listed.</summary>
    public enum S3Step { UseCopy, Download, Request }

    /// <summary>A bucket's change list and the rules for reading it. Does no I/O, so any host can use it.</summary>
    public sealed partial class S3ChangeList
    {
        private const string VersionMarker = ".s3version";

        public const string ModuleType = "module";

        private readonly Dictionary<string, S3Change> _latest = new(StringComparer.Ordinal);

        public S3ChangeList(string revision, IReadOnlyList<S3Change> objects)
        {
            Revision = revision;
            Objects = objects;
            foreach (var o in objects)
                if (o.Latest)
                    _latest[o.Key] = o;
        }

        public string Revision { get; }
        public IReadOnlyList<S3Change> Objects { get; }

        private sealed record Body(string Revision, List<S3Change> Objects);

        /// <summary>Null when <paramref name="json"/> is not a change list.</summary>
        public static S3ChangeList Parse(ReadOnlySpan<byte> json)
        {
            try
            {
                var body = JsonSerializer.Deserialize<Body>(json, JsonSerializerOptions.Web);
                return body?.Revision is null || body.Objects is null || body.Objects.Any(o => o?.Key is null)
                    ? null
                    : new S3ChangeList(body.Revision, body.Objects);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>The latest version at <paramref name="key"/>.</summary>
        public S3Change Find(string key) => _latest.GetValueOrDefault(key);

        public S3Change FindById(Guid id, string prefix) => FindById(Objects, id, prefix);

        /// <summary>
        /// An id match is that exact version; a baseId match is the latest version. A copy of a module that
        /// kept its ids never stands in for it.
        /// </summary>
        public static T FindById<T>(IEnumerable<T> objects, Guid id, string prefix) where T : class, IS3Version
        {
            prefix = NormalizePrefix(prefix);
            var candidates = objects
                .Where(o => o.Key.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(o => o.Key, StringComparer.Ordinal)
                .ThenByDescending(o => o.Version)
                .ToList();
            return candidates.Where(o => Guid.TryParse(o.Id, out var g) && g == id).MaxBy(Rank)
                ?? candidates.Where(o => o.Latest && Guid.TryParse(o.BaseId, out var g) && g == id)
                    .MaxBy(o => (Rank(o), o.Version));

            static int Rank(T o) => o.Type != ModuleType ? 0 : o.Altered ? 1 : 2;
        }

        public static string NormalizePrefix(string prefix)
        {
            prefix = (prefix ?? string.Empty).Replace('\\', '/').Trim('/');
            return prefix.Length == 0 ? string.Empty : prefix + "/";
        }

        public static string Hash(ReadOnlySpan<byte> content) => Convert.ToHexStringLower(SHA256.HashData(content));

        /// <summary>A null <paramref name="sha256"/> states nothing to check against.</summary>
        public static bool Matches(string sha256, ReadOnlySpan<byte> content) =>
            sha256 is null || string.Equals(sha256, Hash(content), StringComparison.OrdinalIgnoreCase);

        public static S3Step Plan(S3Change listed, string copySha256) =>
            listed?.Sha256 is null ? S3Step.Request
            : string.Equals(listed.Sha256, copySha256, StringComparison.OrdinalIgnoreCase) ? S3Step.UseCopy
            : S3Step.Download;

        /// <summary>Where a version sits in the bucket's mirror: its key, or <c>{id}.s3version{ext}</c> beside it.</summary>
        public static string MirrorName(S3Change version)
        {
            if (version.Latest)
                return version.Key;
            if (!Guid.TryParse(version.Id, out var id))
                return null;
            var folder = version.Key[..(version.Key.LastIndexOf('/') + 1)];
            return $"{folder}{id}{VersionMarker}{Path.GetExtension(version.Key)}";
        }

        public static bool IsVersionCopy(string fileName, out Guid id)
        {
            id = default;
            var match = VersionCopyName().Match(fileName);
            return match.Success && Guid.TryParse(match.Groups[1].Value, out id);
        }

        [GeneratedRegex(@"^([0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12})\.s3version(\.[^.]*)?$")]
        private static partial Regex VersionCopyName();
    }
}
