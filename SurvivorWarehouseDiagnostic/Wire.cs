using Kiln;

namespace Bisdat.SurvivorWarehouseDiagnostic;

internal enum Operation : byte { Inspect, Begin, Open, End, Row, RosterReady, Error, Resume }

internal sealed record Notice(Operation Op, string Run, uint Survivor, uint Entity, string Reason, uint Attempt = 0, string Detail = "", uint NameTag = 0, uint Workshop = 0) : INetMessage<Notice>
{
    public void Encode(NetWriter w) => w.Byte((byte)Op).String(Run).UInt32(Survivor).UInt32(Entity).String(Reason).UInt32(Attempt).String(Detail).UInt32(NameTag).UInt32(Workshop);
    public static Notice Decode(ref NetReader r) => new((Operation)r.Byte(), r.String(64) ?? "",
        r.UInt32(), r.UInt32(), r.String(1024) ?? "", r.UInt32(), r.String(1024) ?? "", r.UInt32(), r.UInt32());
}

internal sealed record OpenAsk(string Run, uint Attempt) : INetMessage<OpenAsk>
{
    public void Encode(NetWriter w) => w.String(Run).UInt32(Attempt);
    public static OpenAsk Decode(ref NetReader r) => new(r.String(64) ?? "", r.UInt32());
}

internal enum MenuAction : byte { List, Select, Finish, Blocked }

internal sealed record MenuAsk(MenuAction Action, string Token, uint Value = 0) : INetMessage<MenuAsk>
{
    public bool Accepts(Notice reply) => reply.Run == Token && (reply.Op == Operation.Error || Action switch
    {
        MenuAction.List => reply.Op is Operation.Row or Operation.RosterReady or Operation.Resume,
        MenuAction.Select => reply.Op == Operation.Begin && reply.Survivor == Value && reply.Reason == "selected",
        MenuAction.Finish or MenuAction.Blocked => reply.Op == Operation.End,
        _ => false
    });

    public void Encode(NetWriter w) => w.Byte((byte)Action).String(Token).UInt32(Value);
    public static MenuAsk Decode(ref NetReader r) => new((MenuAction)r.Byte(), r.String(64) ?? "", r.UInt32());
}
