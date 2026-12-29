using System.IO;

namespace Aion.Data;

public record RepositoryFilePath(SlashPath Root, SlashPath Relative)
{
    public SlashPath Directory => Path.GetDirectoryName(Relative) ?? string.Empty;

    /// <summary>Identifies a configuration by directory and basename, regardless of file format.</summary>
    public string Name => Directory.Join(Path.GetFileNameWithoutExtension(Relative));

    public string Extension => Path.GetExtension(Relative);

    public SlashPath Full => Root.Join(Relative);

    public override string ToString() => Full;

    public static implicit operator string(RepositoryFilePath filePath) => filePath.ToString();
}