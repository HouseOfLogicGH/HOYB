using CleverGirl.App;

string? scanPath = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : null;
bool smokeTest = args.Contains("--smoke-test");

new App(scanPath, smokeTest).Run();
