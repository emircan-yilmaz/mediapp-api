namespace MediApp.Api.Common;

public static class DotEnv
{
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
            // A real environment variable wins over the file, as with dotenv.
            if (Environment.GetEnvironmentVariable(name) is null)
            {
                values[name.Replace("__", ":")] = Unquote(text[(separator + 1)..].Trim());
            }
        }

        return configuration.AddInMemoryCollection(values);
    }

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
