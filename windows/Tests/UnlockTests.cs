using System.Text.Json;

namespace KeepTomorrow.Tests;

public class UnlockTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset Day(int n) => Start.AddDays(n);

    private readonly LockState state = new() { PinHash = Pin.Create("4821") };

    [Fact]
    public void RightPinOpensAndResetsFailures()
    {
        Unlock.TryPin(state, "0000", Start);
        Assert.Equal(Unlock.PinResult.Ok, Unlock.TryPin(state, "4821", Start));
        Assert.Equal(0, state.Failures);
    }

    [Fact]
    public void WrongPinsMakeYouWaitLongerAndLonger()
    {
        for (var i = 0; i < 3; i++) Assert.Equal(Unlock.PinResult.Wrong, Unlock.TryPin(state, "1111", Start));
        Assert.Equal(Unlock.PinResult.TryLater, Unlock.TryPin(state, "4821", Start.AddSeconds(1))); // Even the right PIN waits.
        Assert.Equal(Unlock.PinResult.Wrong, Unlock.TryPin(state, "1111", Start.AddSeconds(30)));
        Assert.Equal(TimeSpan.FromSeconds(60), Pin.WaitAfter(state.Failures));
        Assert.Equal(TimeSpan.FromDays(1), Pin.WaitAfter(100)); // Capped at a day.
    }

    [Fact]
    public void PinsMustBeFourDigitsOrMore()
    {
        Assert.True(Pin.IsValid("0123"));
        Assert.False(Pin.IsValid("123"));
        Assert.False(Pin.IsValid("12a4"));
    }

    [Fact]
    public void WaitingPeriodOpensAfterSevenDays()
    {
        var waiting = new LockState { Mode = UnlockMode.WaitingPeriod };
        Assert.Null(Unlock.ReadyAt(waiting));
        Unlock.Request(waiting, Day(1));
        Unlock.Request(waiting, Day(3)); // Asking again doesn't restart it.
        Assert.False(Unlock.IsReady(waiting, Day(7)));
        Assert.True(Unlock.IsReady(waiting, Day(8)));
        Unlock.CancelRequest(waiting);
        Assert.False(Unlock.IsReady(waiting, Day(9)));
        Unlock.Request(waiting, Day(9));
        Unlock.CancelRequest(waiting);
        Assert.Null(Unlock.ReadyAt(waiting));
        Unlock.Request(waiting, Day(11));
        Assert.Equal(Day(18), Unlock.ReadyAt(waiting));
    }

    [Fact]
    public void AnUnusedUnlockLapsesAfterTwoDays()
    {
        var waiting = new LockState { Mode = UnlockMode.WaitingPeriod };
        Unlock.Request(waiting, Day(1));
        Assert.True(Unlock.IsReady(waiting, Day(9)));
        Assert.False(Unlock.IsReady(waiting, Day(10)));
        Assert.True(Unlock.HasLapsed(waiting, Day(10)));
    }

    [Fact]
    public void TrustedPersonModeHasAThirtyDayEscape()
    {
        Unlock.Request(state, Day(1));
        Assert.False(Unlock.IsReady(state, Day(30)));
        Assert.True(Unlock.IsReady(state, Day(31)));
    }

    [Fact]
    public void SwitchingACategoryOffNeedsAnUnlockButSwitchingOnDoesNot()
    {
        Assert.False(Unlock.IsNeededFor([], [Category.Skins]));
        Assert.False(Unlock.IsNeededFor([Category.Skins], [Category.Skins, Category.Crypto]));
        Assert.True(Unlock.IsNeededFor([Category.Skins], []));
        Assert.True(Unlock.IsNeededFor([Category.Skins, Category.Crypto], [Category.Skins, Category.Trading]));
    }

    [Fact]
    public void OnlySwitchingACategoryOnGoesAheadWithoutAnUnlock()
    {
        state.Categories = [Category.Skins];
        Assert.Equal(Unlock.Approval.NotNeeded, Unlock.Approve(state, new(Command.SetCategories, Categories: [Category.Skins, Category.Crypto]), Start, Start));
        Request[] changes =
        [
            new(Command.SetCategories, Categories: []),
            new(Command.SetCategories, Categories: [Category.Crypto]),
            new(Command.Lock, Mode: UnlockMode.WaitingPeriod),
            new(Command.Remove),
        ];
        foreach (var change in changes) Assert.Equal(Unlock.Approval.NeedsUnlock, Unlock.Approve(state, change, Start, Start));
    }

    [Fact]
    public void ThePinApprovesAChangeAndEndsAnUnlockRequest()
    {
        Unlock.Request(state, Day(1));
        Assert.Equal(Unlock.Approval.WrongPin, Unlock.Approve(state, new(Command.Remove, "1111"), Day(2), null));
        Assert.Equal(1, state.Failures);
        Assert.Equal(Unlock.Approval.Approved, Unlock.Approve(state, new(Command.Remove, "4821"), Day(2), null)); // Works offline too.
        Assert.Null(Unlock.ReadyAt(state));
    }

    [Fact]
    public void AFinishedWaitApprovesOneChange()
    {
        var waiting = new LockState { Mode = UnlockMode.WaitingPeriod, Categories = [Category.Skins] };
        Unlock.Request(waiting, Day(1));
        Assert.Equal(Unlock.Approval.NeedsUnlock, Unlock.Approve(waiting, new(Command.Remove), Day(7), Day(7)));
        Assert.Equal(Unlock.Approval.Approved, Unlock.Approve(waiting, new(Command.SetCategories, Categories: []), Day(8), Day(8)));
        Assert.Equal(Unlock.Approval.NeedsUnlock, Unlock.Approve(waiting, new(Command.Remove), Day(8), Day(8))); // Used up.
    }

    [Fact]
    public void TheWaitCountsByTheServersTimeOnly()
    {
        var waiting = new LockState { Mode = UnlockMode.WaitingPeriod };
        Unlock.Request(waiting, Day(1));
        Assert.Equal(Unlock.Approval.NeedsUnlock, Unlock.Approve(waiting, new(Command.Remove), Day(9), Day(2))); // This PC's clock set ahead.
        Assert.Equal(Unlock.Approval.NeedsUnlock, Unlock.Approve(waiting, new(Command.Remove), Day(9), null)); // The server not reached yet.
        Assert.False(Unlock.HasLapsed(waiting, null));
    }

    [Fact]
    public void StateSurvivesSavingAsJson()
    {
        Unlock.TryPin(state, "1111", Start);
        state.Categories = [Category.Crypto, Category.Skins];
        var copy = JsonSerializer.Deserialize<LockState>(JsonSerializer.Serialize(state, Protocol.Json), Protocol.Json)!;
        Assert.Equal(1, copy.Failures);
        Assert.Equal([Category.Crypto, Category.Skins], copy.Categories);
        Assert.Equal(Unlock.PinResult.Ok, Unlock.TryPin(copy, "4821", Start));
    }

    [Fact]
    public void AStateWithoutCategoriesHasNone() =>
        Assert.Empty(JsonSerializer.Deserialize<LockState>("""{"mode":"WaitingPeriod"}""", Protocol.Json)!.Categories);
}
