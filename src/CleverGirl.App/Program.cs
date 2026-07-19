using CleverGirl.App;

// headless check of the trash pipeline: CleverGirl --trash-test <path>
if (args.Length == 2 && args[0] == "--trash-test")
{
    var result = Trash.MoveToTrash(args[1], out string? error);
    Console.WriteLine($"{result}{(error is null ? "" : $": {error}")}");
    return;
}

// headless MFT benchmark: CleverGirl --mft-test <driveRoot>
if (args.Length == 2 && args[0] == "--mft-test")
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    Console.WriteLine($"elevated: {CleverGirl.Core.Mft.MftScanner.IsElevated}, ntfs root: {CleverGirl.Core.Mft.MftScanner.IsNtfsVolumeRoot(args[1])}");
    var session = CleverGirl.Core.Scanner.Start(args[1], new Progress<CleverGirl.Core.ScanProgress>(p =>
    {
        if (p.Note is not null) Console.WriteLine($"note: {p.Note}");
    }));
    session.Completion.GetAwaiter().GetResult();
    CleverGirl.Core.Scanner.Aggregate(session.Root);
    Console.WriteLine($"{sw.Elapsed.TotalSeconds:0.0}s  dirs+files: {session.Root.FileCount:N0} files, total {session.Root.TotalSize / (1024.0 * 1024 * 1024):0.00} GB");
    return;
}

string? scanPath = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : null;
bool smokeTest = args.Contains("--smoke-test");

new App(scanPath, smokeTest).Run();
