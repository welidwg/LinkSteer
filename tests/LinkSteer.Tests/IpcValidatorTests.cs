using LinkSteer.Core.Adapters;
using LinkSteer.Core.Ipc;
using LinkSteer.Core.Rules;
using LinkSteer.Core.Storage;

namespace LinkSteer.Tests;

public sealed class IpcValidatorTests
{
    [Fact]
    public void TryValidateAcceptsValidSetRules()
    {
        var req = new IpcRequest(
            IpcCommand.SetRules,
            Rules: [new AppRule(Guid.NewGuid(), @"C:\Games\FC27.exe", new AdapterRef("{GUID}", "", ""))]);

        Assert.True(IpcValidator.TryValidate(req, out string err));
        Assert.Empty(err);
    }

    [Fact]
    public void TryValidateRejectsInvalidCommandOrMissingPayload()
    {
        Assert.False(IpcValidator.TryValidate(null, out _));
        Assert.False(IpcValidator.TryValidate(new IpcRequest((IpcCommand)999), out _));
        Assert.False(IpcValidator.TryValidate(new IpcRequest(IpcCommand.SetGlobalEnabled, GlobalEnabled: null), out _));
        Assert.False(IpcValidator.TryValidate(new IpcRequest(IpcCommand.SetRules, Rules: null), out _));
    }

    [Fact]
    public void TryValidateRejectsEmptyGuidOrBadExePath()
    {
        var emptyId = new AppRule(Guid.Empty, "game.exe", new AdapterRef("{G}", "", ""));
        var badPath = new AppRule(Guid.NewGuid(), "bad\0path.exe", new AdapterRef("{G}", "", ""));
        var noAdapter = new AppRule(Guid.NewGuid(), "game.exe", new AdapterRef("", "", ""));

        Assert.False(IpcValidator.TryValidate(new IpcRequest(IpcCommand.SetRules, Rules: [emptyId]), out _));
        Assert.False(IpcValidator.TryValidate(new IpcRequest(IpcCommand.SetRules, Rules: [badPath]), out _));
        Assert.False(IpcValidator.TryValidate(new IpcRequest(IpcCommand.SetRules, Rules: [noAdapter]), out _));
    }

    [Fact]
    public void TryValidateChecksSetDataCaps()
    {
        var valid = new IpcRequest(IpcCommand.SetDataCaps, DataCaps: [new AdapterDataCap("{G-USB}", 10, 0)]);
        var invalid = new IpcRequest(IpcCommand.SetDataCaps, DataCaps: [new AdapterDataCap("", -1, 0)]);

        Assert.True(IpcValidator.TryValidate(valid, out _));
        Assert.False(IpcValidator.TryValidate(invalid, out _));
    }

    [Fact]
    public void TryValidateAcceptsCombineLinesRuleWithEmptyAdapterAndRejectsInvalidMode()
    {
        var combine = new AppRule(Guid.NewGuid(), "steam.exe", new AdapterRef("", "", ""), Mode: RoutingMode.CombineLines);
        var invalidMode = new AppRule(Guid.NewGuid(), "steam.exe", new AdapterRef("{G}", "", ""), Mode: (RoutingMode)99);

        Assert.True(IpcValidator.TryValidate(new IpcRequest(IpcCommand.SetRules, Rules: [combine]), out string err));
        Assert.Empty(err);
        Assert.False(IpcValidator.TryValidate(new IpcRequest(IpcCommand.SetRules, Rules: [invalidMode]), out _));
    }
}
