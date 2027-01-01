using Aion.Data;
using Xunit;

namespace Aion.Tests.Data;

public class FilePatternTest
{
    [Theory]
    [InlineData("**")]
    [InlineData("example-dir/**")]
    [InlineData("example-dir/")]
    [InlineData(@"example-dir\**")]
    public void RejectsDirectoryPatterns(string pattern)
    {
        Assert.Throws<FilePatternWithoutFileName>(() => FilePattern.Parse(pattern));
    }
}
