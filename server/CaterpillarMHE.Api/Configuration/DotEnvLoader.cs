namespace CaterpillarMHE.Api.Configuration;

/// <summary>
/// Safely loads KEY=VALUE entries from a local .env file without overwriting
/// already-defined OS or test environment variables.
/// </summary>
public static class DotEnvLoader
{
    public static IReadOnlyDictionary<string, string?> LoadFromSolutionRoot()
    {
        string? envPath = FindEnvFile(Directory.GetCurrentDirectory())
            ?? FindEnvFile(AppContext.BaseDirectory);

        if (envPath is null)
        {
            return new Dictionary<string, string?>();
        }

        return LoadFile(envPath);
    }

    public static IReadOnlyDictionary<string, string?> LoadFile(string filePath)
    {
        var parsed = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (!File.Exists(filePath)) return parsed;

        foreach (string rawLine in File.ReadAllLines(filePath))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line[7..].TrimStart();
            }

            int eqIdx = line.IndexOf('=');
            if (eqIdx <= 0) continue;

            string key = line[..eqIdx].Trim();
            if (string.IsNullOrEmpty(key)) continue;

            string value = ParseValue(line[(eqIdx + 1)..]);
            parsed[key] = value;

            // Never override existing process/container environment variables
            if (Environment.GetEnvironmentVariable(key) is null && !string.IsNullOrEmpty(value))
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }

        return parsed;
    }

    private static string ParseValue(string rawValue)
    {
        string trimmed = rawValue.Trim();
        if (trimmed.Length == 0) return string.Empty;

        char first = trimmed[0];
        if ((first == '"' || first == '\'') && trimmed.Length >= 2)
        {
            int closing = FindClosingQuote(trimmed, first);
            if (closing > 0)
            {
                string inner = trimmed[1..closing];
                return first == '"' ? inner.Replace("\\\"", "\"").Replace("\\n", "\n") : inner;
            }
        }

        // Strip inline comments for unquoted values (only when preceded by whitespace)
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] == '#' && i > 0 && char.IsWhiteSpace(trimmed[i - 1]))
            {
                return trimmed[..i].TrimEnd();
            }
        }

        return trimmed;
    }

    private static int FindClosingQuote(string text, char quote)
    {
        for (int i = 1; i < text.Length; i++)
        {
            if (text[i] == quote && (quote == '\'' || text[i - 1] != '\\'))
            {
                return i;
            }
        }
        return -1;
    }

    private static string? FindEnvFile(string startDirectory)
    {
        var dir = new DirectoryInfo(startDirectory);
        for (int i = 0; i < 6 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir.FullName, ".env");
            if (File.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        return null;
    }
}
