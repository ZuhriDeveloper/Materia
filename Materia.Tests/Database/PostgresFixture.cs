using System.Diagnostics;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Materia.Tests.Database;

/// <summary>
/// A throwaway PostgreSQL server in Docker, removed after the tests. It never touches the
/// development database.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    // The image production runs; see deploy/docker-compose.prod.yml.
    private readonly PostgreSqlContainer? _server = DockerFactAttribute.CanRun
        ? new PostgreSqlBuilder("pgvector/pgvector:pg17").Build()
        : null;

    public Task InitializeAsync() => _server?.StartAsync() ?? Task.CompletedTask;

    public Task DisposeAsync() => _server?.DisposeAsync().AsTask() ?? Task.CompletedTask;

    /// <summary>Connection string for a database that does not exist yet; migrating creates it.</summary>
    public string NewDatabase() => new NpgsqlConnectionStringBuilder(_server!.GetConnectionString())
    {
        Database = $"test_{Guid.NewGuid():N}",
    }.ConnectionString;
}

/// <summary>
/// Skips the test when Docker is not running on a developer's machine. On CI it always runs, so
/// a missing Docker fails the build instead of quietly dropping the test.
/// </summary>
public sealed class DockerFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> Available = new(() =>
        Environment.GetEnvironmentVariable("CI") is { Length: > 0 } || DockerResponds());

    public static bool CanRun => Available.Value;

    public DockerFactAttribute()
    {
        if (!CanRun) Skip = "Docker is not running.";
    }

    private static bool DockerResponds()
    {
        try
        {
            using var docker = Process.Start(new ProcessStartInfo("docker", "info")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            docker.OutputDataReceived += (_, _) => { };
            docker.ErrorDataReceived += (_, _) => { };
            docker.BeginOutputReadLine();
            docker.BeginErrorReadLine();
            if (docker.WaitForExit(TimeSpan.FromSeconds(10))) return docker.ExitCode == 0;

            docker.Kill();
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // The docker command is not installed.
            return false;
        }
    }
}
