using System.Text.RegularExpressions;

namespace UOAS.Contracts;

public sealed record ArchiveImportFile(string Name, long Bytes);
public sealed record ArchiveImportRequest(ArchiveImportFile[] Files);
public sealed record ArchiveImportStarted(Guid Id);
public sealed record ArchiveImportCompleted(string Folder);

public static partial class ArchiveImport
{
    public const int MaxFiles = 32;
    public const int ChunkBytes = 4 * 1024 * 1024;
    public const long MaxBytes = 2L * 1024 * 1024 * 1024;
    public const string StagingPrefix = ".upload-";

    [GeneratedRegex(@"^(art(idx)?|gumpart|gumpidx|hues|tiledata|fonts|unifont[0-9]*|map[0-9]+x?|staidx[0-9]+x?|statics[0-9]+x?)\.mul\z", RegexOptions.CultureInvariant)]
    private static partial Regex SupportedName();

    [GeneratedRegex(@"^map([0-9]+x?)\.mul$", RegexOptions.CultureInvariant)]
    private static partial Regex MapName();

    public static ArchiveImportFile[] Validate(ArchiveImportFile[]? files)
    {
        if (files is null || files.Length is 0 or > MaxFiles)
            throw new ArgumentException($"Select 1 to {MaxFiles} MUL files.");

        var normalized = new ArchiveImportFile[files.Length];
        var names = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        for (int i = 0; i < files.Length; i++)
        {
            var file = files[i];
            if (file is null || string.IsNullOrEmpty(file.Name) || file.Name.Length > 64 || file.Bytes < 0 || file.Bytes > MaxBytes)
                throw new ArgumentException("Invalid MUL file name or size.");

            string name = file.Name.ToLowerInvariant();
            if (!SupportedName().IsMatch(name) || !names.Add(name))
                throw new ArgumentException($"Unsupported or duplicate MUL file name: {file.Name}");
            if (file.Bytes == 0 && !name.StartsWith("statics", StringComparison.Ordinal))
                throw new ArgumentException($"The file is empty: {name}");

            total += file.Bytes;
            normalized[i] = new(name, file.Bytes);
        }

        if (total == 0 || total > MaxBytes)
            throw new ArgumentException("Select a nonempty import of at most 2 GiB.");

        RequirePair("art.mul", "artidx.mul");
        RequirePair("gumpart.mul", "gumpidx.mul");
        foreach (string name in names)
        {
            if (name.StartsWith("map", StringComparison.Ordinal))
            {
                string facet = MapName().Match(name).Groups[1].Value;
                if (!names.Contains($"staidx{facet}.mul") || !names.Contains($"statics{facet}.mul"))
                    throw new ArgumentException($"Select {name}, staidx{facet}.mul and statics{facet}.mul together.");
            }
            else if (name.StartsWith("staidx", StringComparison.Ordinal) || name.StartsWith("statics", StringComparison.Ordinal))
            {
                string facet = name[(name.StartsWith("staidx", StringComparison.Ordinal) ? 6 : 7)..^4];
                if (!names.Contains($"map{facet}.mul"))
                    throw new ArgumentException($"Select map{facet}.mul, staidx{facet}.mul and statics{facet}.mul together.");
            }
        }

        return normalized;

        void RequirePair(string first, string second)
        {
            if (names.Contains(first) != names.Contains(second))
                throw new ArgumentException($"Select {first} and {second} together.");
        }
    }
}
