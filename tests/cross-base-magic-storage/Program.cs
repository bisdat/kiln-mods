using CrossBaseMagicStorage;
using Kiln;

var mod = new CrossBaseMagicStorageMod();
var tick = mod.Context.Tick;
Players.All.AddRange([new(new(1), 11), new(new(2), 22)]);
Bases.All.AddRange([new(1, null, [new(100), new(100), new(101)]), new(2, 22, [new(102)])]);
Crafting.Refuse = 101;
mod.OnLoad();
Content.Ready = false;
tick.Advance(5);
Expect();
Content.Ready = true;
tick.Advance(5);
var filter = Crafting.LastOptions ?? throw new Exception("missing source options");
if (!filter.Altar) throw new Exception("linked Magic Chests must opt in to altar and Flame upgrade payment");
var stock = Enumerable.Range(1, 4000).Select(i => new ItemId((uint)i));
if (filter.Filter != CraftSourceFilter.Allow || filter.Items is null ||
    !stock.Where(filter.Items.Contains).Select(i => i.Value).SequenceEqual(new uint[] { 1, 2, 3 }))
    throw new Exception("oversized stock must retain only direct inputs, category choices and placement materials");
Expect((1,100), (2,100), (2,102));
Crafting.Refuse = 0;
tick.Advance(5);
Expect((1,100), (2,100), (2,102), (1,101), (2,101));
Bases.All.RemoveAt(0);
Players.All.RemoveAt(0);
tick.Advance(5);
Expect((2,102));
Bases.All.Add(new(3, null, Enumerable.Range(200, 35).Select(i => new EntityId(i)).ToArray()));
tick.Advance(5);
if (Crafting.Links.Count != 13) throw new Exception("registration batch limit");
tick.Advance(.04);
tick.Advance(.04);
if (Crafting.Links.Count != 36) throw new Exception("queued links starved");
BaseMembers.Available = false;
tick.Advance(5);
Expect();
BaseMembers.Available = true;
tick.Advance(5);
mod.OnUnload();
tick.Advance(5);
Expect();
Console.WriteLine("Registration lifecycle passed.");

static void Expect(params (int,int)[] expected)
{
    if (!Crafting.Links.SetEquals(expected)) throw new Exception("unexpected active links");
}
