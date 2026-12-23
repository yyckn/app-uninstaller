using System.ComponentModel;
using System.IO;
using System.Diagnostics;

namespace LightUninstall;

internal enum ResidualKind { Application, Category, Folder, File, Registry, Information }
internal enum FileDisposal { Recycle, Permanent }

internal sealed class ResidualNode : INotifyPropertyChanged
{
    private readonly ResidualNode? parent;
    private readonly Candidate? candidate;
    private readonly DateTime created, written;
    private readonly long length;
    private readonly List<ResidualNode> children = [];
    private bool? selected = false;
    private int checkedChildren, partialChildren;

    public event PropertyChangedEventHandler? PropertyChanged;
    internal event Action? SelectionChanged;
    public ResidualKind Kind { get; }
    public string Display { get; }
    public string Label { get; private set; }
    public string Reason => candidate?.Reason ?? "";
    internal bool NeedsReview => candidate != null ? !candidate.Recommended && !candidate.ReadOnly : parent?.NeedsReview == true;
    public IReadOnlyList<ResidualNode> Children => children;
    public bool CanSelect { get; private set; } = true;
    private int selectableChildren;
    public bool Expanded => Kind == ResidualKind.Application || Kind == ResidualKind.Category && (CanSelect || parent?.CanSelect == false) ||
        (candidate != null && children.Count <= 12);
    public string Icon => Kind switch
    {
        ResidualKind.Application => "\uE71D", ResidualKind.Registry => "\uE713",
        ResidualKind.Category => "\uE8B3", ResidualKind.Information => "\uE946",
        ResidualKind.Folder => "\uE8B7", _ => "\uE8A5"
    };

    public bool? Selected
    {
        get => selected;
        set
        {
            if (!CanSelect || value == null || value == selected) return;
            SelectBranch(value.Value);
            var group = this;
            while (group.parent != null) group = group.parent;
            group.SelectionChanged?.Invoke();
        }
    }

    private void SelectBranch(bool value)
    {
        if (!CanSelect || selected == value) return;
        if (children.Count == 0) Change(value);
        else foreach (var child in children) child.SelectBranch(value);
    }

    // Keep parent state in O(depth) even for a directory containing thousands of siblings.
    private void Change(bool? value)
    {
        if (selected == value) return;
        var old = selected;
        selected = value;
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
        if (parent == null) return;
        if (old == true) parent.checkedChildren--;
        if (old == null) parent.partialChildren--;
        if (value == true) parent.checkedChildren++;
        if (value == null) parent.partialChildren++;
        parent.Change(parent.checkedChildren == parent.selectableChildren ? true :
            parent.checkedChildren + parent.partialChildren == 0 ? false : null);
    }

    private ResidualNode(string app)
    {
        Kind = ResidualKind.Application;
        Label = Display = app;
    }

    private ResidualNode(ResidualNode owner, string group)
    {
        Kind = ResidualKind.Category;
        parent = owner;
        Label = Display = group;
    }

    private void Append(ResidualNode child)
    {
        children.Add(child);
        if (child.CanSelect) selectableChildren++;
    }

    private ResidualNode(ResidualNode parent, Candidate? root, FileSystemInfo? entry)
    {
        this.parent = parent;
        candidate = root;
        CanSelect = root?.ReadOnly != true;
        Kind = !CanSelect ? ResidualKind.Information : entry == null ? ResidualKind.Registry :
            entry is DirectoryInfo ? ResidualKind.Folder : ResidualKind.File;
        Display = root?.Display ?? entry!.FullName;
        Label = root?.ValueName ?? root?.Display ?? entry!.Name;
        if (root?.Registry == true && root.ValueName == null) Label = @"HKCU\Software\" + root.Path;
        if (entry == null) return;
        created = entry.CreationTimeUtc;
        written = entry.LastWriteTimeUtc;
        if (entry is FileInfo file) length = file.Length;
    }

    internal static ResidualNode Build(string app, IEnumerable<Candidate> matches, CancellationToken token, out int skipped,
        HashSet<string>? seen = null)
    {
        seen ??= new(StringComparer.OrdinalIgnoreCase);
        var group = new ResidualNode(app);
        int remaining = 100_000, omitted = 0;
        foreach (var section in matches.GroupBy(m => m.Group).OrderBy(g => g.First().ReadOnly ? 2 : g.First().Recommended ? 0 : 1))
        {
            var category = new ResidualNode(group, section.Key);
            foreach (var item in section)
            {
                token.ThrowIfCancellationRequested();
                if (item.Registry || item.ReadOnly)
                {
                    if (seen.Add(item.Display)) category.Append(new(category, item, null));
                }
                else Add(category, item, item.SingleFile ? new FileInfo(item.Path) : new DirectoryInfo(item.Path), 0);
            }
            category.CanSelect = category.selectableChildren > 0;
            category.Label += $" ({category.children.Count})";
            if (category.children.Count > 0) group.Append(category);
        }
        group.CanSelect = group.selectableChildren > 0;
        foreach (var category in group.children)
            if (category.children[0].candidate?.Recommended == true)
                foreach (var node in category.children)
                    if (node.children.Count == 0) node.SelectBranch(true);
        skipped = omitted;
        return group;

        void Add(ResidualNode parent, Candidate? root, FileSystemInfo entry, int depth)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (remaining <= 0 || depth > 80 || !entry.Exists || (entry.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    entry.Name.EndsWith(".", StringComparison.Ordinal) || entry.Name.EndsWith(" ", StringComparison.Ordinal) ||
                    entry.Name.IndexOf(':') >= 0)
                { omitted++; return; }
                // Matching directories can overlap, even across a batch. A file must only
                // have one checkbox so deselecting it cannot leave another copy selected.
                if (!seen.Add(entry.FullName)) return;
                var node = new ResidualNode(parent, root, entry);
                parent.Append(node);
                remaining--;
                if (entry is not DirectoryInfo dir) return;
                foreach (var child in dir.EnumerateFileSystemInfos())
                {
                    if (remaining <= 0) { omitted++; break; }
                    Add(node, null, child, depth + 1);
                }
                node.children.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) :
                    StringComparer.CurrentCultureIgnoreCase.Compare(a.Label, b.Label));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { omitted++; }
        }
    }

    internal IEnumerable<ResidualNode> Selection()
    {
        if (Selected == false) yield break;
        foreach (var child in children)
            foreach (var node in child.Selection()) yield return node;
        if (Kind is not (ResidualKind.Application or ResidualKind.Category) && Selected == true) yield return this;
    }

    private void ValidatePath()
    {
        for (var node = this; node != null && node.Kind != ResidualKind.Category; node = node.parent)
        {
            FileSystemInfo entry = node.Kind == ResidualKind.File ? new FileInfo(node.Display) : new DirectoryInfo(node.Display);
            if (!entry.Exists || (entry.Attributes & FileAttributes.ReparsePoint) != 0 ||
                entry.CreationTimeUtc != node.created || !entry.FullName.Equals(node.Display, StringComparison.Ordinal) ||
                (entry is FileInfo file && (file.Length != node.length || file.LastWriteTimeUtc != node.written)))
                throw new IOException("路径或内容已变化，请重新扫描。");
        }
    }

    internal CleanupResult Clean(InstalledApp app, bool force, bool deep, CancellationToken token,
        IProgress<string>? progress = null, FileDisposal disposal = FileDisposal.Recycle)
    {
        if (Kind != ResidualKind.Application) throw new InvalidOperationException();
        if (disposal is not (FileDisposal.Recycle or FileDisposal.Permanent))
            throw new ArgumentOutOfRangeException(nameof(disposal));
        var result = new CleanupResult(disposal);
        ScanResult scan;
        try
        {
            scan = Recovery.Scan(app, force, deep, token: token, progress: progress);
            token.ThrowIfCancellationRequested();
            if (scan.BlockedReason != null)
            {
                result.Fail(app.Name, scan.BlockedReason);
                return result;
            }
            progress?.Report("复核完成，正在清理所选残留…");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            result.Cancelled = true;
            return result;
        }
        var allowed = scan.Items.Where(c => !c.ReadOnly).ToHashSet();
        var elapsed = Stopwatch.StartNew();
        long nextUpdate = 0;
        foreach (var root in children.SelectMany(group => group.children).Where(c => c.CanSelect && c.Selected != false))
        {
            if (token.IsCancellationRequested) break;
            var item = root.candidate!;
            if (!allowed.Contains(item))
            {
                result.Fail(root.Display, "关联或登记状态已改变，请重新扫描。");
                continue;
            }
            foreach (var node in root.Selection())
            {
                if (token.IsCancellationRequested) break;
                try
                {
                    if (node.Kind == ResidualKind.Registry)
                    {
                        Recovery.Quarantine(app, item);
                        result.Keys++;
                    }
                    else
                    {
                        node.ValidatePath();
                        if (token.IsCancellationRequested) break;
                        bool folder = node.Kind == ResidualKind.Folder;
                        if (disposal == FileDisposal.Recycle) RecycleBin.Move(node.Display, folder);
                        else if (folder) Directory.Delete(node.Display, recursive: false);
                        else File.Delete(node.Display);
                        if (folder) result.Folders++;
                        else result.Files++;
                    }
                }
                catch (OperationCanceledException) { result.Cancelled = true; return result; }
                catch (Exception ex) { result.Fail(node.Display, ex.Message); }
                if (progress != null && !token.IsCancellationRequested && elapsed.ElapsedMilliseconds >= nextUpdate)
                {
                    nextUpdate = elapsed.ElapsedMilliseconds + 250;
                    progress.Report($"正在清理，已处理 {result.Files + result.Folders + result.Keys} 项，失败 {result.Failed} 项");
                }
            }
        }
        result.Cancelled = token.IsCancellationRequested;
        return result;
    }
}

internal sealed class CleanupResult
{
    internal FileDisposal Disposal { get; }
    internal CleanupResult(FileDisposal disposal = FileDisposal.Recycle) => Disposal = disposal;
    internal int Files, Folders, Keys, Failed;
    internal bool Cancelled;
    private readonly List<string> errors = [];
    internal void Fail(string path, string error)
    {
        Failed++;
        if (errors.Count < 8) errors.Add($"{path}  ·  {error}");
    }

    public override string ToString()
    {
        var action = Disposal == FileDisposal.Recycle ? "已移至回收站" : "已永久删除";
        var summary = Files + Folders > 0 ? $"{action} {Files} 个文件、{Folders} 个空文件夹。" : "";
        if (Keys > 0) summary += $"已隔离 {Keys} 个注册表项。";
        if (summary.Length == 0) summary = "未清理任何项目。";
        return summary + (Cancelled ? "已停止后续清理。" : "") +
            (Failed == 0 ? "" : $"\n有 {Failed} 项未能处理。\n" + string.Join("\n", errors));
    }
}
