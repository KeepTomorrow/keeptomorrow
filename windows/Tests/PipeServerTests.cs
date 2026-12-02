using KeepTomorrow.Service;

namespace KeepTomorrow.Tests;

public class PipeServerTests
{
    [Theory]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{"command":"NoSuchCommand"}""")]
    public void TurnsDownWhatIsNotARequest(string line) => Assert.Null(PipeServer.Parse(line));

    [Fact]
    public void ReadsARequest() =>
        Assert.Equal(new Request(Command.Unlock, "2580"), PipeServer.Parse("""{"command":"Unlock","pin":"2580"}"""));
}
