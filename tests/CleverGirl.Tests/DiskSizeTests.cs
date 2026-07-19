using CleverGirl.Core;

namespace CleverGirl.Tests;

public class DiskSizeTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 4096)]
    [InlineData(4095, 4096)]
    [InlineData(4096, 4096)]
    [InlineData(4097, 8192)]
    public void RoundToCluster_RoundsUpToClusterBoundary(long logical, long expected)
    {
        Assert.Equal(expected, DiskSize.RoundToCluster(logical));
    }

    [Fact]
    public void GetSizeOnDisk_RealFile_ReturnsPlausibleAllocation()
    {
        var path = Path.Combine(Path.GetTempPath(), $"clevergirl-{Guid.NewGuid():N}.bin");
        try
        {
            File.WriteAllBytes(path, new byte[5000]);
            long size = DiskSize.GetSizeOnDisk(path, 5000);

            Assert.True(size >= 4096, $"expected at least one cluster, got {size}");
            Assert.Equal(0, size % 512);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void GetSizeOnDisk_MissingFile_FallsBackToClusterRounding()
    {
        long size = DiskSize.GetSizeOnDisk(Path.Combine(Path.GetTempPath(), "does-not-exist-anywhere.bin"), 100);
        Assert.Equal(4096, size);
    }
}
