using CleverGirl.App;

// headless check of the trash pipeline: CleverGirl --trash-test <path>
if (args.Length == 2 && args[0] == "--trash-test")
{
    var result = Trash.MoveToTrash(args[1], out string? error);
    Console.WriteLine($"{result}{(error is null ? "" : $": {error}")}");
    return;
}

string? scanPath = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : null;
bool smokeTest = args.Contains("--smoke-test");

new App(scanPath, smokeTest).Run();
