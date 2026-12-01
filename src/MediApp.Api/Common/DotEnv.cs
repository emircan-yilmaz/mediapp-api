namespace MediApp.Api.Common;

/// <summary>
/// Reads local development secrets from the .env file at the repository root, as dotenv does in Node. Names are in
/// the environment variable form: <c>Jwt__SigningKey</c> becomes the setting <c>Jwt:SigningKey</c>. Production has
/// no .env file; there the same names come as real environment variables.
/// </summary>
public static class DotEnv
{
    /// <summary>
    /// Adds the values in the .env next to MediApp.slnx, found by walking up from <paramref name="directory"/>.
    /// As with dotenv, a real environment variable of the same name wins over the file.
    /// </summary>
    public static IConfigurationBuilder AddDotEnvFile(this IConfigurationBuilder configuration, string directory)
    {
        if (Find(directory) is not { } path)
        {
            return configuration;
        }

        var values = new Dictionary<string, string?>();
        foreach (var line in File.ReadLines(path))
        {
            var text = line.Trim();
            var separator = text.IndexOf('=');
            if (text.StartsWith('#') || separator <= 0)
            {
                continue;
            }

            var name = text[..separator].Trim();
            if (Environment.GetEnvironmentVariable(name) is null)
            {
                values[name.Replace("__", ":")] = Unquote(text[(separator + 1)..].Trim());
            }
        }

        return configuration.AddInMemoryCollection(values);
    }

    /// <summary>The .env at the repository root, or null when there is none.</summary>
    private static string? Find(string directory)
    {
        for (var current = new DirectoryInfo(directory); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "MediApp.slnx")))
            {
                var path = Path.Combine(current.FullName, ".env");
                return File.Exists(path) ? path : null;
            }
        }

        return null;
    }

    private static string Unquote(string value) =>
        value.Length >= 2 && value[0] == value[^1] && value[0] is '"' or '\'' ? value[1..^1] : value;
}
