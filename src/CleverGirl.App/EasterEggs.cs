using System.Numerics;
using CleverGirl.Core;

namespace CleverGirl.App;

/// <summary>Jurassic Park reactions to what the user selects.</summary>
public sealed class EasterEggs
{
    private bool _cleverGirlFired;

    /// <summary>Call when a new scan starts so one-shot eggs can fire again.</summary>
    public void Reset() => _cleverGirlFired = false;

    public void OnSelect(PickTarget target, Scene scene)
    {
        FsNode? node = target.File ?? (target.IsAggregate ? null : target.Dir.Node);
        if (node is null) return;

        if (!_cleverGirlFired && scene.LargestFile is { } biggest && ReferenceEquals(node, biggest))
        {
            _cleverGirlFired = true;
            Ui.Toasts.Add("Clever girl...", new Vector4(0.95f, 0.75f, 0.35f, 1f), 4.5);
        }

        if (node.Kind == FsNodeKind.Symlink)
            Ui.Toasts.Add("Life finds a way", new Vector4(0.35f, 0.95f, 0.45f, 1f), 3.5);

        if (IsRecycleBin(node))
            Ui.Toasts.Add("That is one big pile of shit.", new Vector4(0.75f, 0.6f, 0.35f, 1f), 4.5);
    }

    private static bool IsRecycleBin(FsNode node) =>
        node.IsDirectory &&
        (node.Name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) ||
         node.Name.Equals("RECYCLER", StringComparison.OrdinalIgnoreCase) ||
         node.Name.Equals("Trash", StringComparison.Ordinal) ||
         node.Name.StartsWith(".Trash", StringComparison.Ordinal));
}
