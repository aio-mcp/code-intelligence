using System.Diagnostics;
using Xunit;

namespace AioMcp.Plugins.CodeIntelligence.Tests
{
    /// <summary>
    /// Runs the zsh MCP runner's scripted self-test mode so the plugin is exercised through the same
    /// JSON-RPC discovery and execution flow an LLM client uses.
    /// </summary>
    /// <remarks>
    /// The runner is a single zsh script at <c>scripts/runner.zsh</c>. Set the <c>AIO_MCP</c>
    /// environment variable to override the CLI executable used by the runner; it defaults to
    /// <c>aio-mcp</c> on <c>PATH</c>.
    /// </remarks>
    /// <example>
    /// <code>
    /// dotnet test tests/AioMcp.Plugins.CodeIntelligence.Tests
    /// </code>
    /// </example>
    public sealed class PluginRunnerTests
    {
        /// <summary>
        /// Executes <c>zsh scripts/runner.zsh --test</c> and fails with captured output when any
        /// scripted behavioural check fails.
        /// </summary>
        /// <returns>A task that completes when the runner process exits.</returns>
        [Fact]
        public async Task Runner_self_tests_pass()
        {
            var root = FindRepositoryRoot();
            var runnerPath = Path.Combine(root, "scripts", "runner.zsh");
            Assert.True(File.Exists(runnerPath), $"Expected runner script '{runnerPath}' to exist.");

            var startInfo = new ProcessStartInfo
            {
                FileName = "zsh",
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add(runnerPath);
            startInfo.ArgumentList.Add("--test");

            var aioMcp = Environment.GetEnvironmentVariable("AIO_MCP");
            if (!string.IsNullOrWhiteSpace(aioMcp))
            {
                startInfo.Environment["AIO_MCP"] = aioMcp;
            }

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Failed to start the runner process.");

            var standardOutputTask = process.StandardOutput.ReadToEndAsync();
            var standardErrorTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            var standardOutput = await standardOutputTask;
            var standardError = await standardErrorTask;
            Assert.True(
                process.ExitCode == 0,
                $"Runner self-tests failed with exit code {process.ExitCode}.\n" +
                $"STDOUT:\n{standardOutput}\nSTDERR:\n{standardError}");
            Assert.Contains("PASS ", standardOutput);
        }

        /// <summary>
        /// Walks upward from the test assembly output directory to find the repository root.
        /// </summary>
        /// <returns>The absolute path containing <c>CodeIntelligence.slnx</c> and <c>scripts/runner.zsh</c>.</returns>
        /// <exception cref="InvalidOperationException">The repository root could not be located.</exception>
        private static string FindRepositoryRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "CodeIntelligence.slnx")) &&
                    File.Exists(Path.Combine(directory.FullName, "scripts", "runner.zsh")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new InvalidOperationException(
                $"Could not locate the repository root containing CodeIntelligence.slnx from '{AppContext.BaseDirectory}'.");
        }
    }
}
