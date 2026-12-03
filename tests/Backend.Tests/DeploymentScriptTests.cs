namespace Backend.Tests;

// Static checks on the Ubuntu install scripts (they can't run on a dev machine).
public class DeploymentScriptTests
{
    private static readonly string Dir = FindDeploymentDir();

    // Located from this source file, so it works whatever the build output folder is.
    private static string FindDeploymentDir([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(sourceFile)!, "..", "..", "deployment", "ollama"));

    public static TheoryData<string> Scripts => new()
    {
        "install-ollama.sh", "configure-ollama.sh", "install-model.sh", "check-ai.sh", "uninstall-ollama.sh"
    };

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Scripts_exist_use_strict_mode_and_unix_line_endings(string name)
    {
        string path = Path.Combine(Dir, name);
        Assert.True(File.Exists(path), $"{path} is missing");

        string text = File.ReadAllText(path);
        Assert.StartsWith("#!/usr/bin/env bash", text);
        Assert.Contains("set -", text);
        Assert.Contains("pipefail", text);
        Assert.DoesNotContain("\r\n", text);
    }

    [Fact]
    public void Ollama_defaults_to_localhost_and_refuses_all_interfaces()
    {
        string common = File.ReadAllText(Path.Combine(Dir, "common.sh"));
        string configure = File.ReadAllText(Path.Combine(Dir, "configure-ollama.sh"));

        Assert.Contains("OLLAMA_BIND=\"${OLLAMA_BIND:-127.0.0.1:11434}\"", common);
        Assert.Contains("0.0.0.0:*", configure);
        Assert.Contains("Refusing", configure);
    }

    [Fact]
    public void Default_model_matches_backend_settings()
    {
        string common = File.ReadAllText(Path.Combine(Dir, "common.sh"));
        Assert.Contains("OLLAMA_MODEL=\"${OLLAMA_MODEL:-qwen2.5:3b}\"", common);
        Assert.Equal("qwen2.5:3b", new Backend.Services.AI.OllamaOptions().Model);
    }

    [Fact]
    public void Installer_uses_the_official_source()
    {
        string common = File.ReadAllText(Path.Combine(Dir, "common.sh"));
        Assert.Contains("OLLAMA_INSTALL_URL=\"https://ollama.com/install.sh\"", common);
    }
}
