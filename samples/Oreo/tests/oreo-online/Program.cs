using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net;
using System.Net.Sockets;
using BlazorCncnetClient.Infrastructure.Online;
using BlazorCncnetClient.Infrastructure.Plugins;
using CnCNetClient.Contracts;
using Microsoft.Extensions.DependencyInjection;

// Use a fresh sandbox containing the plugin, a sample Resources/ClientDefinitions.ini
// and Z, A, B game fixtures. Each has its own muted Oreo.exe and spawnmap.ini.
var root = Path.GetFullPath(args[0]);
var install = args.Length > 1 ? Path.GetFullPath(args[1]) : root;
if (!File.Exists(Path.Combine(root,".oreo-online-fixture"))) throw new Exception("Use a dedicated test fixture, see README.");
Environment.SetEnvironmentVariable("CNCNET_INSTALL_ROOT", install);
var catalog = new PluginCatalog();
catalog.Discover(install);
var services = new ServiceCollection();
catalog.RegisterServices(services);
foreach(var plugin in catalog.Plugins) Console.WriteLine($"Plugin {plugin.Id}: {plugin.State} {plugin.Error}");
using var provider = services.BuildServiceProvider();
using var scope = provider.CreateScope();
var registrations = scope.ServiceProvider.GetServices<IOnlineGameAdapter>().ToArray();
var registry = new OnlineGameAdapterRegistry(registrations);
var adapter = registry.Resolve("oreo") ?? throw new Exception("Plugin not loaded: " +
    string.Join(", ",catalog.Plugins.Select(x => x.Id+" "+x.Error)));
Check(registrations.Length==1 && new OnlineGameAdapterRegistry([]).Resolve("OREO")==null &&
    new OnlineGameAdapterRegistry([adapter,adapter]).Resolve("OREO")==null, "no default or conflicting adapter chosen");
Check(registry.Resolve("yr")==null && adapter.AcceptRoom("#cncnet-oreo-game1234567") &&
    !adapter.AcceptRoom("#cncnet-yr-game1234567") && !adapter.AcceptRoom("#cncnet-oreo-gameabcdefg")
    && adapter.FollowChannel("OREO",false,false) && !adapter.FollowChannel("yr",false,true)
    && adapter.FollowChannel("public",true,false), "real PluginCatalog discovery, DI, filters");
Check(!adapter.GetType().Assembly.GetReferencedAssemblies().Any(a => a.Name is "BlazorCncnetClient" or "CnCNetClient.Tools" or "CnCNetClient.Domain"),"plugin dependency isolation");
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
var token=deadline.Token;
using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback,0));
int port=((IPEndPoint)server.Client.LocalEndPoint!).Port;
var z=new Room("Z",root,adapter,port);
var a=new Room("A",root,adapter,port);
var b=new Room("B",root,adapter,port);
var all=new[]{z,a,b};
async Task Start()
{
    var before=z.Messages.Count(m=>m.Command=="O2PREP");
    z.StartTask=z.Session.StartAsync(z.Snapshot,token).AsTask();
    await Wait(()=>z.Messages.Count(m=>m.Command=="O2PREP")>before);
}
async Task Wait(Func<bool> condition)
{
    while(!condition()) await Task.Delay(10,token);
}
async Task Deliver(Room r, RoomCommand command) =>
    await r.Session.ReceiveAsync(r.Snapshot,command,token);
void Check(bool pass,string name)
{
    if(!pass) throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
await Deliver(a,new RoomCommand("Z","START","old"));
await Deliver(a,new RoomCommand("B","O2PREP","bogus"));
await Deliver(a,new RoomCommand("Z","O2PREP",$"1;Z;127.0.0.1:{port+1}:1;B;127.0.0.1:{port+1}:2;A;127.0.0.1:{port+1}:3"));
Check(a.Begins==0 && a.Messages.Single().Command=="O2NO","unprepared START, non-host PREP and wrong relay rejected");
await Start();
var prep=z.Last("O2PREP");
await Task.WhenAll(Deliver(a,prep),Deliver(a,prep),Deliver(b,prep));
await z.Session.StartAsync(z.Snapshot,token);
await Wait(()=>a.Has("O2ACK") && b.Has("O2ACK"));
var ack=a.Last("O2ACK");
await Task.WhenAll(Deliver(z,ack),Deliver(z,ack),Deliver(z,ack with { Arguments="00000000000000000000 "+ack.Arguments.Split(' ')[1] }));
Check(z.Commits==0 && a.Begins==1 && z.Begins==1, "duplicate PREP/start-button/ACK and stale ACK");
await Deliver(z,b.Last("O2ACK"));
await z.StartTask.WaitAsync(token);
var start=z.Last("START");
await Task.WhenAll(Deliver(a,start),Deliver(b,start),Deliver(b,start));
await Deliver(a,new RoomCommand("Z","O2STOP",ack.Arguments.Split(' ')[0]+" timeout"));
Check(all.All(r=>r.Commits==1 && r.Prepares==1 && r.Active && r.GameId==z.GameId) && start.Arguments==prep.Arguments,
    "three real --probe results, observer, AI, exactly one commit per seat, late STOP ignored");
var plan=z.Plan!;
using(var game=new UdpClient(new IPEndPoint(IPAddress.Loopback,plan.Peers.Single(x=>x.Name=="Z").Port)))
{
    var peer=new IPEndPoint(IPAddress.Loopback,plan.Peers.Single(x=>x.Name=="A").Port);
    await game.SendAsync(new byte[]{1,2},peer,token);
    var pkt=await server.ReceiveAsync(token);
    Check(pkt.Buffer.SequenceEqual(new byte[]{0x12,0x34,0xAB,0xCD,1,2}),"V2 outgoing bytes");
    foreach(byte[] frame in new byte[][]{[1],[0,4,0x12,0x34,5],[0xAB,0xCD,0,4,6],[0xAB,0xCD,0x12,0x34,7]})
        await server.SendAsync(frame,pkt.RemoteEndPoint,token);
    var reply=await game.ReceiveAsync(token);
    Check(reply.RemoteEndPoint.Equals(peer) && reply.Buffer.SequenceEqual(new byte[]{7}),"V2 reply and unknown peer filtering");
}
foreach(var r in all) await r.Exit();
await Deliver(a,prep);
Check(a.Begins==1 && all.All(r=>!r.Active),"exit and stale PREP");
a.ChangeSeed=true;
await Start();
var next=z.Last("O2PREP");
await Deliver(a,next);
await Wait(()=>a.Messages.Count(m=>m.Command=="O2ACK")==2);
await Deliver(z,a.Last("O2ACK"));
await z.StartTask.WaitAsync(token);
await Deliver(a,z.Last("O2STOP"));
Check(!a.Active && !z.Active && z.Commits==1 && z.Last("O2STOP").Arguments.EndsWith(" 6"),"mismatched game options stop both clients");
a.ChangeSeed=false;
await Start();
await z.End(LaunchEnd.Timeout);
await z.StartTask.WaitAsync(token);
Check(!z.Active && z.Last("O2STOP").Arguments.EndsWith(" timeout"),"timeout before probe completion");
z.Snapshot=z.Snapshot with { Humans=["Z","A"] };
a.Snapshot=a.Snapshot with { Humans=["A","Z"] };
z.BoundaryIds=true;
await Start();
var again=z.Last("O2PREP");
Check(again.Arguments.Contains($";Z;127.0.0.1:{port}:1;") && again.Arguments.EndsWith(":65535"),
    "V2 low ID 1 and signed -1 normalized to 65535");
await Deliver(a,again);
await Wait(()=>a.Messages.Count(m=>m.Command=="O2ACK")==3);
await Deliver(z,a.Last("O2ACK"));
await z.StartTask.WaitAsync(token);
await Deliver(a,z.Last("START"));
Check(z.Commits==2 && a.Commits==2 && z.Active && a.Active,"two-player restart after cancellation");
await z.Exit();
await a.Exit();
await Start();
var reject=z.Last("O2PREP");
a.FailBegin=true;
await Deliver(a,reject);
Check(!a.Active && a.Last("O2NO").Arguments.EndsWith(" roster"), "guest snapshot error replies without waiting for timeout");
a.FailBegin=false;
await Deliver(a,reject);
var tag=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(reject.Arguments)))[..20];
await Deliver(z,new RoomCommand("A","O2NO",tag+" probe"));
await z.StartTask.WaitAsync(token);
await Deliver(a,z.Last("O2STOP"));
Check(!z.Active && !a.Active && z.Commits==2 && a.Commits==2,"negative ACK cancels both sides before commit");
z.DuplicateIds=true;
await z.Session.StartAsync(z.Snapshot,token);
Check(!z.Active && z.Commits==2 && z.Last("O2PREP")==reject,"duplicate relay IDs rejected before PREP");
z.DuplicateIds=false;
z.FailPrepare=true;
await z.Session.StartAsync(z.Snapshot,token);
Check(!z.Active && z.Commits==2 && z.Last("O2PREP")==reject,"spawn preparation failure releases attempt without PREP or START");
z.FailPrepare=false;
int priorAllocations=z.Allocations;
z.Snapshot=z.Snapshot with {Humans=["Z"], SelectedRelay=null};
await z.Session.StartAsync(z.Snapshot,token);
Check(z.Commits==3 && z.Allocations==priorAllocations && !z.Plan!.WriteSourceIndex,"solo skips relay and probe");
await z.Exit();
foreach(var r in all) await r.Session.DisposeAsync();

sealed class Room:IOnlineRoomHost
{
    readonly string name, folder;
    public OnlineRoomSnapshot Snapshot;
    public IOnlineRoomSession Session;
    public Task StartTask=Task.CompletedTask;
    public ConcurrentQueue<RoomCommand> Messages=new();
    public int Begins, Commits, Prepares, GameId, Allocations;
    public bool Active, ChangeSeed, DuplicateIds, FailPrepare, FailBegin, BoundaryIds;
    LaunchAttempt? attempt;
    IAsyncDisposable? bridge;
    public OnlineSpawnPlan? Plan;
    public Room(string n,string root,IOnlineGameAdapter adapter,int port)
    {
        name=n;folder=Path.Combine(root,n);
        if(!File.Exists(Path.Combine(folder,"spawnmap.ini"))) throw new Exception("Missing test map");
        var relay=new RelayEndpoint("127.0.0.1",port);
        Snapshot=new(1,"#cncnet-oreo-game1234567",n,"Z",n=="Z"?["B","Z","A"]:["A","B","Z"],relay,[relay]);
        Session=adapter.Open(this);
    }
    public bool Has(string op)=>Messages.Any(m=>m.Command==op);
    public RoomCommand Last(string op)=>Messages.Last(m=>m.Command==op);
    public long CurrentRevision=>1;
    public LaunchAttempt? TryBegin(long revision,TimeSpan timeout,int? gameId=null)
    {
        if(FailBegin) throw new InvalidOperationException("Map not selected");
        if(Active)throw new Exception("already active");
        Active=true;Begins++;GameId=gameId??(100+Begins);
        return attempt=new(Guid.NewGuid(),GameId,CancellationToken.None);
    }
    void Require(Guid id){if(!Active||id!=attempt?.Id)throw new Exception("stale");}
    public ValueTask<ImmutableArray<RelaySlot>> AllocateAsync(Guid id)
    {
        Require(id);Allocations++;
        return ValueTask.FromResult(Snapshot.Humans.Select(n=>new RelaySlot(n,DuplicateIds ? 1200 : BoundaryIds ? (n=="Z"?1:-1) : n switch{"Z"=>0x1234,"A"=>0xABCD,_=>0x4321})).ToImmutableArray());
    }
    public bool TryAttach(Guid id,IAsyncDisposable value){Require(id);bridge=value;return true;}
    public ValueTask<PreparedSpawn> PrepareAsync(Guid id,OnlineSpawnPlan plan)
    {
        Require(id);Plan=plan;Prepares++;
        if(FailPrepare)throw new IOException("intentional test error");
        var source=Snapshot.Humans.OrderBy(n=>n=="Z"?0:1).ThenBy(n=>n).ToArray();
        if(!plan.SourceOrder.SequenceEqual(source)||!plan.MultiOrder.SequenceEqual(source.OrderBy(n=>n==name?0:1))
            ||plan.Tunnel!=null ||(source.Length>1 && (!plan.WriteSourceIndex||plan.Peers.Any(p=>p.Ip!="127.0.0.1"||p.Port<=0))))
            throw new Exception("wrong spawn plan");
        string file=Path.Combine(folder,"spawn.ini");
        var text=$"[Settings]\nPlayerCount={source.Length}\nAIPlayers=1\nGameID={GameId}\nGameMode=1\nSeed={(ChangeSeed?44:42)}\n";
        for(int i=0;i<source.Length;i++){
            string player=plan.MultiOrder[i];
            if(i>0)text+=$"[Other{i}]\n";
            int s=Array.IndexOf(source,player);
            text+=$"Name={player}\nSide={s}\nColor={s}\nIsSpectator={(player=="B"?"Yes":"No")}\nSourceIndex={s}\n";
        }
        text+="[SpawnLocations]\n";
        for(int i=0;i<source.Length;i++)text+=$"Multi{i+1}={Array.IndexOf(source,plan.MultiOrder[i])}\n";
        for(int i=0;i<source.Length;i++)if(plan.MultiOrder[i]!="B")
            text+=$"[Multi{i+1}_Alliances]\nHouseAllyOne={plan.MultiOrder.IndexOf(plan.MultiOrder[i]=="Z"?"A":"Z")}\n";
        File.WriteAllText(file,text);
        return ValueTask.FromResult(new PreparedSpawn(folder,file,Path.Combine(folder,"spawnmap.ini")));
    }
    public ValueTask SendAsync(string op,string args,CancellationToken ct)
    {ct.ThrowIfCancellationRequested();if(op=="START")throw new Exception();Messages.Enqueue(new(name,op,args));return default;}
    public void Report(RoomNotice n){if(n.Level!=RoomNoticeLevel.Info)Console.WriteLine($"Notice {name}: {n.Message}");}
    public ValueTask<LaunchOutcome> CommitAsync(Guid id,string? args)
    {
        Require(id);Commits++;
        if((name=="Z")!=(args!=null)) throw new Exception("wrong commit role");
        if(args!=null)Messages.Enqueue(new(name,"START",args));
        return ValueTask.FromResult(LaunchOutcome.Success);
    }
    public async ValueTask CancelAsync(Guid id,string reason){Require(id);Console.WriteLine($"Cancel {name}: {reason}");await End(LaunchEnd.Cancelled);}
    public async Task End(LaunchEnd reason){await Release();await Session.EndedAsync(attempt!.Id,reason);}
    public async Task Exit(){await Release();await Session.ProcessExitedAsync(attempt!.Id,0);}
    async Task Release(){Active=false;if(bridge!=null)await bridge.DisposeAsync();bridge=null;}
}
