using ansekai;
using Xunit;

public class SdkInfoTests
{
    [Fact]
    public void names_itself_unity()
    {
        Assert.Equal("unity", SdkInfo.kName);
    }
}
