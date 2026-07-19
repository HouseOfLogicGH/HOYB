namespace CleverGirl.Core;

public enum FsNodeKind { File, Directory, Symlink }

public sealed class FsNode
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public FsNodeKind Kind { get; init; }

    /// <summary>Own size on disk for files; 0 for directories.</summary>
    public long SizeOnDisk { get; set; }

    /// <summary>Aggregated subtree size; filled by <see cref="Scanner.Aggregate"/>.</summary>
    public long TotalSize { get; set; }

    /// <summary>Aggregated file count; filled by <see cref="Scanner.Aggregate"/>.</summary>
    public int FileCount { get; set; }

    public bool AccessDenied { get; set; }
    public FsNode? Parent { get; set; }
    public List<FsNode> Children { get; } = new();

    public bool IsDirectory => Kind == FsNodeKind.Directory;
}
