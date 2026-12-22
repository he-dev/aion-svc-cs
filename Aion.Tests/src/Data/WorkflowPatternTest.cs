using System;
using Aion.Data;
using Xunit;

namespace Aion.Tests.Data;

public class WorkflowPatternTest
{
    [Theory]
    [InlineData("**")]
    [InlineData("example-dir/**")]
    [InlineData("example-dir/")]
    [InlineData(@"example-dir\**")]
    public void RejectsDirectoryPatterns(string pattern)
    {
        Assert.Throws<ArgumentException>(() => WorkflowPattern.Parse(pattern));
    }
}
