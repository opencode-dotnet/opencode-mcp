using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using OpenCode.Mcp.Hosting;

namespace OpenCode.Mcp.Tests.Hosting;

/// <summary>The client carries the state of a call, and an attacker can write one. It decides whose session goes on and which question an answer belongs to.</summary>
public sealed class CallStatesTests
{
    private readonly CallStates _states = new(HttpAuthorizationPolicy.ResolveToken("a-token").CreateStateKey("secret"), TimeProvider.System);

    /// <summary>Any server with the same token takes it, whatever the order of the inputs.</summary>
    [Test]
    public async Task Read_Should_Return_The_State_Of_This_Call()
    {
        var state = new CallState(CallStates.Name(Call("wait", "a", "b")), DateTimeOffset.UtcNow) { SessionId = "ses_1", Question = new OpenQuestion("per_1", "why", ["x"]) };
        var read = new CallStates(HttpAuthorizationPolicy.ResolveToken("a-token").CreateStateKey("secret"), TimeProvider.System).Read(Call("wait", "b", "a", _states.Write(state)));
        await Assert.That(read?.SessionId).IsEqualTo("ses_1");
        await Assert.That(read?.Question?.Id).IsEqualTo("per_1");
        await Assert.That(_states.Read(Call("wait", "a", "b"))).IsNull();
    }

    [Test]
    [Arguments("changed")]
    [Arguments("without a signature")]
    [Arguments("no state at all")]
    [Arguments("of another tool")]
    [Arguments("of other inputs")]
    [Arguments("of another call that looks the same in one line")]
    [Arguments("of a server with another token")]
    [Arguments("made with the token alone")]
    [Arguments("too old")]
    public async Task Read_Should_Refuse_A_State_That_Is(string kind)
    {
        var time = new Clock();
        var states = new CallStates(HttpAuthorizationPolicy.ResolveToken("a-token").CreateStateKey("secret"), time);
        var call = Call("wait", "a", "b");
        var good = states.Write(new CallState(CallStates.Name(call), DateTimeOffset.UtcNow));
        call = kind switch
        {
            "changed" => Call("wait", "a", "b", (good[0] == 'A' ? 'B' : 'A') + good[1..]),
            "without a signature" => Call("wait", "a", "b", good.Split('.')[0]),
            "no state at all" => Call("wait", "a", "b", "?.?"),
            "of another tool" => Call("reply", "a", "b", good),
            "of other inputs" => Call("wait", "a", "c", good),
            "of another call that looks the same in one line" => Call("wait", "a\n1\nb", "c", states.Write(new CallState(CallStates.Name(Call("wait", "a", "b\n1\nc")), DateTimeOffset.UtcNow))),
            "made with the token alone" => Call("wait", "a", "b", new CallStates(HttpAuthorizationPolicy.ResolveToken("a-token").CreateStateKey(null), time).Write(new CallState(CallStates.Name(call), DateTimeOffset.UtcNow))),
            "of a server with another token" => Call("wait", "a", "b", new CallStates(HttpAuthorizationPolicy.ResolveToken("another").CreateStateKey("secret"), time).Write(new CallState(CallStates.Name(call), DateTimeOffset.UtcNow))),
            _ => Call("wait", "a", "b", good),
        };
        time.Ahead = kind == "too old" ? TimeSpan.FromMinutes(3) : TimeSpan.Zero;
        await Assert.That(() => states.Read(call)).ThrowsExactly<McpException>().WithMessageContaining("[call_expired]", StringComparison.Ordinal);
    }

    private static CallToolRequestParams Call(string tool, string first, string second, string? state = null) => new()
    {
        Name = tool,
        Arguments = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [first] = JsonElement.Parse("1"), [second] = JsonElement.Parse("1") },
        RequestState = state,
    };

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
    }
}
