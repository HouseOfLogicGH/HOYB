namespace CleverGirl.Core.Mft;

/// <summary>Pure assembly of parsed MFT entries into an FsNode tree.</summary>
public static class MftTreeBuilder
{
    public const long RootIndex = 5;
    private const long FirstUserIndex = 16;

    public static FsNode AssembleTree(string volumeRoot, IReadOnlyDictionary<long, MftEntry> entries)
    {
        var root = new FsNode { Name = volumeRoot, FullPath = volumeRoot, Kind = FsNodeKind.Directory };

        // index children by parent
        var byParent = new Dictionary<long, List<MftEntry>>();
        foreach (var e in entries.Values)
        {
            if (!e.InUse || e.Name is null) continue;
            if (e.Index == RootIndex) continue;
            if (e.Index < FirstUserIndex) continue;                       // system metafile records
            if (e.ParentIndex == e.Index) continue;                       // self-parented (never valid below root)
            if (e.ParentIndex == RootIndex && e.Name.StartsWith('$') &&
                !e.Name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase))
                continue;                                                 // $-metafiles at root (keep the bin for the easter egg)

            if (!byParent.TryGetValue(e.ParentIndex, out var list))
                byParent[e.ParentIndex] = list = new List<MftEntry>();
            list.Add(e);
        }

        // DFS from the root; unreachable entries (orphans, cycles) drop out naturally
        var stack = new Stack<(long Index, FsNode Node)>();
        stack.Push((RootIndex, root));
        while (stack.Count > 0)
        {
            var (index, parentNode) = stack.Pop();
            if (!byParent.TryGetValue(index, out var children)) continue;
            foreach (var e in children)
            {
                var node = new FsNode
                {
                    Name = e.Name!,
                    FullPath = Path.Combine(parentNode.FullPath, e.Name!),
                    Kind = e.IsDirectory ? FsNodeKind.Directory : FsNodeKind.File,
                    Parent = parentNode,
                    SizeOnDisk = e.IsDirectory ? 0 : e.AllocatedSize,
                };
                parentNode.Children.Add(node);
                if (e.IsDirectory)
                    stack.Push((e.Index, node));
            }
        }
        return root;
    }
}
