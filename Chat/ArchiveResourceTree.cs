using System.Globalization;
using System.Text.Json.Serialization;
using tms_backend.Catalogue.CollectiveAccess;
using tms_backend.Catalogue.CollectiveAccess.Models;

namespace tms_backend.Chat;

/// <summary>One node of the archive resource tree served to the chat UI; digital objects are the selectable leaves.</summary>
internal sealed record ResourceNode(string Kind, string Id, string Label, bool HasChildren, bool Selectable,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Path = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? LeafKeys = null);

/// <summary>
/// Builds the CollectiveAccess archive hierarchy (works → versions/paratexts → digital objects)
/// as a lazily loaded, 5-minute-cached snapshot for resource selection in chat.
/// </summary>
internal sealed class ArchiveResourceTree(SearchClient searchClient, ItemClient itemClient, IHostApplicationLifetime lifetime)
{
    private readonly object _gate = new();
    private Task<Snapshot>? _snapshot;
    private DateTimeOffset _expiresAt;

    public async Task<ResourceNode[]> ListAsync(string? search, string? parentKind, string? parentId, bool descendants,
        CancellationToken token)
    {
        var snapshot = await CurrentSnapshot().WaitAsync(token);
        if (parentKind != null || parentId != null)
        {
            if (parentKind == null || parentId == null || !snapshot.Nodes.TryGetValue((parentKind, parentId), out var parent))
                return [];

            return descendants
                ? Snapshot.Traverse(parent.Children, []).Where(entry => entry.Branch.Kind == ChatResource.DigitalObjectKind)
                    .DistinctBy(entry => entry.Branch.Key).Select(entry => entry.Branch.Node(entry.Path)).ToArray()
                : parent.Children.Select(child => child.Node()).ToArray();
        }

        if (string.IsNullOrWhiteSpace(search)) return snapshot.Roots.Select(root => root.Node()).ToArray();
        var query = search.Trim();
        return snapshot.Locations.Where(entry => entry.Branch.Kind != "archiveGroup" &&
                (Matches(entry.Branch.Label, query) || Matches(entry.Branch.SearchText, query)))
            .DistinctBy(entry => entry.Branch.Key)
            .Select(entry => entry.Branch.Node(entry.Path)).ToArray();
    }

    private Task<Snapshot> CurrentSnapshot()
    {
        lock (_gate)
        {
            if (_snapshot == null || _snapshot.IsCompleted &&
                (!_snapshot.IsCompletedSuccessfully || DateTimeOffset.UtcNow >= _expiresAt))
            {
                _snapshot = LoadAsync();
                _expiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
            }
            return _snapshot;
        }
    }

    private async Task<Snapshot> LoadAsync()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        var token = timeout.Token;
        var objectsTask = searchClient.GetDigitalObjectsAsync(null, token);
        var workTask = searchClient.GetOccurrencesAsync(Types.Work, token);
        var versionTask = searchClient.GetOccurrencesAsync(Types.WorkVersion, token);
        var paratextTask = searchClient.GetOccurrencesAsync(Types.Paratext, token);
        await Task.WhenAll(objectsTask, workTask, versionTask, paratextTask);

        var documents = objectsTask.Result.Where(record => record.Id > 0 && record.IsParatextDocument)
            .DistinctBy(record => record.Id).ToDictionary(record => record.Id, record => new Branch(
                ChatResource.DigitalObjectKind, Id(record.Id),
                Label(record.Bundles.GetOptionalBundleValue(BundleCodes.ObjectLabel), record.Filename),
                [], $"{record.Filename} {record.Idno}"));

        var documentParents = await itemClient.GetArchiveParentsAsync(documents.Keys, Tables.Objects,
            [Types.Paratext], "manifestation_of", token);
        var paratexts = Folders("paratext", paratextTask.Result,
            documentParents.Select(link => (link.Parent, documents[link.Item])));

        var paratextParents = await itemClient.GetArchiveParentsAsync(paratexts.Keys, Tables.Occurrences,
            [Types.Work, Types.WorkVersion], "contextualized_by", token);
        var paratextChildren = paratextParents.Select(link => (link.Parent, paratexts[link.Item])).ToArray();
        var versions = Folders("workVersion", versionTask.Result, paratextChildren);

        var versionParents = await itemClient.GetArchiveParentsAsync(versions.Keys, Tables.Occurrences,
            [Types.Work], "work_manifestation_workversion", token);
        var works = Folders("work", workTask.Result,
            paratextChildren.Concat(versionParents.Select(link => (link.Parent, versions[link.Item]))));

        var nested = works.Values.Concat(versions.Values).Concat(paratexts.Values)
            .SelectMany(branch => branch.Children).Select(branch => branch.Key).ToHashSet();
        var other = Sorted(versions.Values.Concat(paratexts.Values).Concat(documents.Values)
            .Where(branch => !nested.Contains(branch.Key)));
        var roots = Sorted(works.Values);
        return new(other.Length > 0 ? [.. roots, new("archiveGroup", "other", "Other archive documents", other)] : roots);
    }

    private static Dictionary<int, Branch> Folders(string kind, IList<ArchiveOccurrence> records,
        IEnumerable<(int Parent, Branch Child)> children)
    {
        var byParent = children.ToLookup(link => link.Parent, link => link.Child);
        return records.Where(record => record.Id > 0 && byParent.Contains(record.Id))
            .DistinctBy(record => record.Id).ToDictionary(record => record.Id, record => new Branch(kind, Id(record.Id),
                Label(record.Bundles.GetOptionalBundleValue(BundleCodes.OccurrenceLabel), Label(record.Idno, Id(record.Id))),
                Sorted(byParent[record.Id].DistinctBy(child => child.Key)), record.Idno));
    }

    private static Branch[] Sorted(IEnumerable<Branch> branches) => branches
        .OrderBy(branch => branch.Kind == "workVersion" ? 0 : 1)
        .ThenBy(branch => branch.Label, StringComparer.InvariantCultureIgnoreCase)
        .ThenBy(branch => branch.Id, StringComparer.Ordinal).ToArray();

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
    private static string Label(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

    private static bool Matches(string? value, string query) => value != null && CultureInfo.InvariantCulture.CompareInfo
        .IndexOf(value, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private sealed record Branch(string Kind, string Id, string Label, Branch[] Children, string? SearchText = null)
    {
        public (string Kind, string Id) Key => (Kind, Id);
        private string[] LeafKeys { get; } = Children.Length == 0
            ? [$"{Kind}:{Id}"]
            : Children.SelectMany(child => child.LeafKeys).Distinct().ToArray();

        public ResourceNode Node(string[]? path = null) =>
            new(Kind, Id, Label, Children.Length > 0, Kind == ChatResource.DigitalObjectKind, path,
                Children.Length > 0 ? LeafKeys : null);
    }

    private sealed class Snapshot
    {
        public Branch[] Roots { get; }
        public (Branch Branch, string[] Path)[] Locations { get; }
        public Dictionary<(string Kind, string Id), Branch> Nodes { get; }

        public Snapshot(Branch[] roots)
        {
            Roots = roots;
            Locations = Traverse(roots, []).ToArray();
            Nodes = Locations.Select(entry => entry.Branch).DistinctBy(branch => branch.Key).ToDictionary(branch => branch.Key);
        }

        public static IEnumerable<(Branch Branch, string[] Path)> Traverse(Branch[] branches, string[] path)
        {
            foreach (var branch in branches)
            {
                yield return (branch, path);
                foreach (var entry in Traverse(branch.Children, [.. path, branch.Label])) yield return entry;
            }
        }
    }
}
