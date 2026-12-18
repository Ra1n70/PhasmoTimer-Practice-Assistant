using PhasmoTimer;
using System.Diagnostics;
using System.Runtime.InteropServices;
if(args.Contains("--probe-game"))
{
    using var p=Process.GetProcessesByName("Phasmophobia").FirstOrDefault();
    if(p==null)throw new Exception("Game not running");
    var module=p.Modules.Cast<ProcessModule>().First(m=>m.ModuleName=="GameAssembly.dll");
    using var remote=new ProcessMemory(p.Id);
    using var sha=System.Security.Cryptography.SHA256.Create();
    using var assembly=File.OpenRead(module.FileName??throw new Exception("GameAssembly path unavailable"));
    var build=GameBuild.Find(Convert.ToHexString(sha.ComputeHash(assembly)))??throw new Exception("Unsupported game build");
    long baseAddress=module.BaseAddress.ToInt64();
    long photon=remote.StaticFields(baseAddress,build.PhotonRva,"PhotonNetwork");
    long levelFields=remote.StaticFields(baseAddress,build.LevelRva,"LevelController");
    long level=remote.Ptr(levelFields),ghost=remote.Ptr(level+0x40);
    long dictionary=remote.Ptr(photon+0xB0),nodes=remote.Ptr(dictionary+0x28),arrayClass=remote.Ptr(nodes),nodeClass=remote.Ptr(arrayClass+0x40),nodeFields=remote.Ptr(nodeClass+0x80);
    var nodeFieldInfo=Enumerable.Range(0,5).Select(i=>new{Name=remote.Ascii(remote.Ptr(nodeFields+i*32)),Offset=remote.Int(nodeFields+i*32+24)}).ToArray();
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { DictionaryClass=remote.ClassName(dictionary), Used=remote.Int(dictionary+0x18), Capacity=remote.Int(dictionary+0x1C), NodesLength=remote.Ptr(nodes+0x18), ElementSize=remote.Int(arrayClass+0x100), NodeInstanceSize=remote.Int(nodeClass+0xF8), NodeFields=nodeFieldInfo }));
    var views=remote.PhotonViews(photon);
    var result=new { BuildId=build.BuildId,GameRunning=true, ReadOnlyHandleOpened=true, PhotonTypeValidated=photon!=0, LevelTypeValidated=levelFields!=0, InInvestigation=level!=0&&ghost!=0, PhotonViews=views.Length, GhostType=ghost==0?"":remote.ClassName(ghost), GhostAiState=ghost==0?null:remote.Int(ghost+0x30), HuntSynchronized=ghost==0?null:remote.HuntActive(ghost), Crucifixes=level==0?0:remote.List(remote.Ptr(level+0xB8)).Length };
    var json=System.Text.Json.JsonSerializer.Serialize(result);
    Console.WriteLine(json);
    File.WriteAllText("runtime-probe.json",json);
    return;
}
if(args.Contains("--probe-practice"))
{
    using var process=Process.GetProcessesByName("Phasmophobia").FirstOrDefault()??throw new Exception("Game not running");
    var module=process.Modules.Cast<ProcessModule>().First(m=>m.ModuleName=="GameAssembly.dll");
    using var sha=System.Security.Cryptography.SHA256.Create();using var assembly=File.OpenRead(module.FileName!);
    var build=GameBuild.Find(Convert.ToHexString(sha.ComputeHash(assembly)))??throw new Exception("Unknown build");
    using var memory=new ProcessMemory(process.Id);
    long photon=memory.StaticFields(module.BaseAddress.ToInt64(),build.PhotonRva,"PhotonNetwork");
    bool single=photon!=0&&memory.Read(photon+0x38,1) is {Length:1} mode&&mode[0]==1;
    long level=memory.Ptr(memory.StaticFields(module.BaseAddress.ToInt64(),build.LevelRva,"LevelController"));
    long ghost=memory.Ptr(level+0x40);
    long controller=memory.Ptr(memory.StaticFields(module.BaseAddress.ToInt64(),build.GhostControllerRva,"GhostController"));
    bool inInvestigation=level!=0&&memory.ClassName(ghost)=="GhostAI";
    int? identity=GhostPracticeMemory.Read(memory,build,controller,ghost,true,inInvestigation,single);
    var json=System.Text.Json.JsonSerializer.Serialize(new {Build=build.BuildId,SinglePlayer=single,InInvestigation=inInvestigation,ControllerIdentity=inInvestigation?memory.Int(controller+0x28):null,InfoIdentity=inInvestigation?memory.Int(memory.Ptr(ghost+0x38)+0x28):null,TrainingGhostId=identity,DisplayName=GhostPracticeMemory.Name(identity),ReferenceOnly=!single});
    Console.WriteLine(json);File.WriteAllText("training-runtime-probe.json",json);return;
}
if(args.Contains("--probe-motion"))
{
    using var process=Process.GetProcessesByName("Phasmophobia").FirstOrDefault()??throw new Exception("Game not running");
    var module=process.Modules.Cast<ProcessModule>().First(m=>m.ModuleName=="GameAssembly.dll");
    var unity=process.Modules.Cast<ProcessModule>().First(m=>m.ModuleName=="UnityPlayer.dll");
    using var sha=System.Security.Cryptography.SHA256.Create();
    using var assembly=File.OpenRead(module.FileName!);
    var build=GameBuild.Find(Convert.ToHexString(sha.ComputeHash(assembly)))??throw new Exception("Unknown build");
    using var engineFile=File.OpenRead(unity.FileName!);
    if(!GhostSpeedMemory.Supported(build,Convert.ToHexString(sha.ComputeHash(engineFile))))throw new Exception("Unsupported Unity layout");
    using var remote=new ProcessMemory(process.Id);var motionProbe=new MotionSpeedMeter();var clock=Stopwatch.StartNew();
    var observedSpeeds=new List<double>();var commandedSpeeds=new List<double>();int positionsRead=0,huntingFrames=0;
    for(int i=0;i<240;i++)
    {
        long level=remote.Ptr(remote.StaticFields(module.BaseAddress.ToInt64(),build.LevelRva,"LevelController"));
        long ghost=remote.Ptr(level+0x40);
        if(remote.ClassName(ghost)=="GhostAI")
        {
            var position=GhostSpeedMemory.ReadPosition(remote,ghost,build);if(position.HasValue)positionsRead++;
            if(remote.HuntActive(ghost)==true)huntingFrames++;
            if(motionProbe.Observe(ghost,position,clock.Elapsed.TotalSeconds) is {} actual)observedSpeeds.Add(actual);
            if(build.BuildId is "25777209" or "25811160" && GhostSpeedMemory.ReadSetting(remote,ghost) is {} setting)commandedSpeeds.Add(setting);
        }
        else motionProbe.Reset();
        Thread.Sleep(50);
    }
    var summary=new {Build=build.BuildId,PositionSamples=positionsRead,HuntingSamples=huntingFrames,
        ObservedMinimum=observedSpeeds.Count==0?(double?)null:observedSpeeds.Min(),
        ObservedMaximum=observedSpeeds.Count==0?(double?)null:observedSpeeds.Max(),
        ObservedValues=observedSpeeds.Select(x=>Math.Round(x,2)).Distinct().OrderBy(x=>x).ToArray(),
        SettingValues=commandedSpeeds.Select(x=>Math.Round(x,2)).Distinct().OrderBy(x=>x).ToArray()};
    string json=System.Text.Json.JsonSerializer.Serialize(summary);Console.WriteLine(json);File.WriteAllText("motion-runtime-probe.json",json);return;
}
int assertions=0;
void Check(bool ok,string message){if(!ok)throw new Exception(message);assertions++;}
var originalBuild=GameBuild.Find("1785CE30C04666998E3C06A44C7E31F04B055796CF1163BFCFA9A03385A53463");
var updatedBuild=GameBuild.Find("CBBFAFC1B7CBFDB8BA9495CD1E2689905781BE730013A710690FF5D7A78401D1");
Check(originalBuild is {BuildId:"25327237",LevelRva:0x63D7A88,PhotonRva:0x63FD938,GhostControllerRva:0x643A7E8},"original build keeps its own entry addresses");
Check(updatedBuild is {BuildId:"25777209",LevelRva:0x64FC960,PhotonRva:0x6522820,GhostControllerRva:0x655FD08},"updated build selects revised entry addresses");
Check(GameBuild.Find(updatedBuild!.Hash.ToLowerInvariant())==updatedBuild,"hash lookup is case independent");
Check(GameBuild.Find(new string('0',64))==null&&GameBuild.Find("")==null,"unknown executable cannot enable automatic reads");
var e=new TimerEngine();
Check(e.ApplyAutomatic(TimerKind.Incense,"s:1",false,10,10),"ignition");
Check(e[TimerKind.Incense].Elapsed(15)==5,"elapsed");
Check(!e.ApplyAutomatic(TimerKind.Incense,"s:1",false,10,15),"duplicate ignition ignored");
e.Cancel(TimerKind.Incense);
Check(!e.ApplyAutomatic(TimerKind.Incense,"s:1",false,10,18)&&!e[TimerKind.Incense].Active,"cancel survives replay");
Check(e.ApplyAutomatic(TimerKind.Incense,"s:2",false,20,20),"new ignition after cancel");
e.Start(TimerKind.Crucifix,21);e.Cancel(TimerKind.Incense);
Check(e[TimerKind.Crucifix].Active,"independent cancellation");
e.Start(TimerKind.Hunt,30);e.EndHunt(60);
Check(e[TimerKind.Hunt].LastHuntDuration==30&&!e[TimerKind.Hunt].Hunting,"hunt end duration");
Check(e[TimerKind.Hunt].Elapsed(65)==5,"cooldown from end");
e.AutomaticEnabled=false;
Check(!e.ApplyAutomatic(TimerKind.Incense,"s:4",false,75,75),"manual-only mode");
e.AutomaticEnabled=true;
Check(!e.ApplyAutomatic(TimerKind.Incense,"s:4",false,75,76),"disabled event cannot replay");
e.Start(TimerKind.Incense,80);
Check(e[TimerKind.Incense].Active,"manual trigger");
e.Reset();Check(Enum.GetValues<TimerKind>().All(k=>!e[k].Active),"scene reset");
Check(!e.ApplyAutomatic(TimerKind.Hunt,"s:5",false,90,95,true),"idle baseline end ignored");
// Multiple ignition timestamps must survive replacement, cancellation, expiry and scene changes.
var records=new TimerEngine();
var ignitionUtc=new DateTimeOffset(2026,10,4,12,0,0,TimeSpan.Zero);
records.Start(TimerKind.Incense,10,"自动",ignitionUtc);
long firstRecord=records.IncenseRecords.Single().Id;
records.Start(TimerKind.Incense,50,"手动",ignitionUtc.AddSeconds(40));
long secondRecord=records.IncenseRecords.Last().Id;
Check(records.IncenseRecords.Count==2&&records.IncenseRecords[0].Started==10,"second ignition preserves first timestamp");
Check(records.IncenseRecords[1].IgnitedUtc==ignitionUtc.AddSeconds(40),"ignition UTC is preserved");
records.Cancel(TimerKind.Incense);
Check(records.IncenseRecords.Single().Id==firstRecord&&records[TimerKind.Incense].Elapsed(60)==50,"cancel latest restores earlier live record");
Check(!records.CancelIncense(secondRecord),"repeated record cancellation is harmless");
records.Start(TimerKind.Incense,80,"自动",ignitionUtc.AddSeconds(70));
Check(records.PruneIncense(189.999).Count==0,"record retained immediately before 180 seconds");
Check(records.PruneIncense(190).Single().Id==firstRecord&&records.IncenseRecords.Single().Started==80,"exactly 180 expires only old record");
Check(records.PruneIncense(260).Count==1&&!records[TimerKind.Incense].Active,"last expiry clears compact timer");
Check(!records.ApplyAutomatic(TimerKind.Incense,"expired",false,10,200,ignitedUtc:ignitionUtc),"expired automatic ignition is not displayed");
Check(!records.ApplyAutomatic(TimerKind.Incense,"expired",false,10,201),"expired event remains deduplicated");
records.Reset();
records.EndHunt(10);records.Start(TimerKind.Crucifix,20);
records.Start(TimerKind.Incense,25,"自动",ignitionUtc);
long intervalRecord=records.IncenseRecords.Single().Id;
records.Start(TimerKind.Incense,35,"手动",ignitionUtc.AddSeconds(10));
records.Start(TimerKind.Hunt,40);
var huntIntervals=records.LastAttempt!;
Check(huntIntervals.Kind==TimerKind.Hunt&&huntIntervals.SinceHuntEnd==30&&huntIntervals.SinceCrucifixUse==20,"hunt intervals use earlier hunt end and crucifix use");
Check(huntIntervals.Incense.Select(r=>r.Seconds).SequenceEqual(new double[]{15,5}),"hunt snapshots all current ignition intervals");
records.EndHunt(70);
Check(records.LastAttempt==huntIntervals&&huntIntervals.Incense[0].Seconds==15,"hunt end does not advance frozen ignition intervals");
records.CancelIncense(intervalRecord);
Check(records.LastAttempt!.Incense.Count==1&&huntIntervals.Incense.Count==2,"cancel correction updates display without mutating saved snapshot");
records.PruneIncense(215);
Check(records.IncenseRecords.Count==0&&records.LastAttempt!.Incense.Count==1,"expiry removes current records but keeps event snapshot");
records.Start(TimerKind.Crucifix,220);
Check(records.LastAttempt!.SinceCrucifixUse==200&&records.LastAttempt.SinceHuntEnd==150&&records.LastAttempt.Incense.Count==0,"consumption captures interval before replacing crucifix timer");
records.Start(TimerKind.Incense,230);records.Start(TimerKind.Incense,240);
records.Reset();
Check(records.IncenseRecords.Count==0&&records.LastAttempt==null,"scene reset clears all records and interval snapshot");
records.Start(TimerKind.Incense,250);
Check(records.ApplyAutomatic(TimerKind.Hunt,"mid-hunt",true,251,251,true)&&records.LastAttempt==null,"mid-hunt attachment cannot invent hunt-start intervals");
Check(records[TimerKind.Hunt].Source.Contains("接入后"),"mid-hunt elapsed is visibly qualified");
records.Cancel(TimerKind.Hunt);records.Start(TimerKind.Crucifix,260);
Check(records.LastAttempt!.SinceHuntEnd==null,"cancelled hunt cannot become an interval origin");
// Dedicated hunt records must outlive incense display expiry and crucifix events.
var timing=new TimerEngine();
timing.ApplyAutomatic(TimerKind.Incense,"timing:1",false,10,10,ignitedUtc:ignitionUtc);
long olderIgnition=timing.LatestIgnition!.Id;
timing.ApplyAutomatic(TimerKind.Hunt,"timing:2",true,20,20,ignitedUtc:ignitionUtc.AddSeconds(10));
Check(timing.HuntHistory.Single().SinceHuntEnd==null&&timing.HuntHistory.Single().Incense!.Seconds==10,"first hunt has no invented previous end");
timing.ApplyAutomatic(TimerKind.Hunt,"timing:3",false,50,50);
timing.Start(TimerKind.Incense,60,"手动",ignitionUtc.AddSeconds(50));
long newerIgnition=timing.LatestIgnition!.Id;
timing.PruneIncense(250);
Check(timing.IncenseRecords.Count==0&&timing.LatestIgnition!.Id==newerIgnition,"expiry hides incense but preserves next-hunt origin");
timing.ApplyAutomatic(TimerKind.Hunt,"timing:4",true,300,300,ignitedUtc:ignitionUtc.AddSeconds(290));
var savedHunt=timing.HuntHistory.Last();
Check(savedHunt.SinceHuntEnd==250&&savedHunt.Incense!.Seconds==240&&savedHunt.Incense.Id==newerIgnition,"hunt interval starts at end and ignition interval uses latest expired record");
Check(savedHunt.StartedUtc==ignitionUtc.AddSeconds(290)&&savedHunt.Source=="自动","hunt record preserves timestamp and source");
timing.Start(TimerKind.Crucifix,310);
timing.EndHunt(330);timing.PruneIncense(400);
Check(timing.HuntHistory.Last()==savedHunt&&savedHunt.Incense!.Seconds==240,"crucifix and later ticks cannot overwrite frozen hunt timing");
Check(!timing.ApplyAutomatic(TimerKind.Hunt,"timing:4",true,300,410)&&timing.HuntHistory.Count==2,"duplicate automatic start creates no history row");
Check(timing.CancelIncense(newerIgnition)&&timing.HuntHistory.Last().Incense!.Id==olderIgnition&&timing.HuntHistory.Last().Incense!.Seconds==290,"cancel expired latest ignition recomputes from earlier valid ignition");
Check(savedHunt.Incense!.Id==newerIgnition,"cancellation does not mutate previously logged immutable snapshot");
timing.Cancel(TimerKind.Incense);
Check(timing.LatestIgnition==null&&timing.HuntHistory.All(r=>r.Incense==null),"cancel fallback clears ignition measurements when no records remain");
for(int i=0;i<8;i++){timing.Start(TimerKind.Hunt,500+i*50);timing.EndHunt(520+i*50);}
Check(timing.HuntHistory.Count==5&&timing.HuntHistory.First().Started==650&&timing.HuntHistory.Last().Started==850,"history retains exactly five newest hunts");
timing.Cancel(TimerKind.Hunt);
Check(timing.HuntHistory.Count==0,"hunt cancellation clears uncertain hunt references and history");
timing.ApplyAutomatic(TimerKind.Hunt,"timing:mid",true,900,900,true);
Check(timing.HuntHistory.Count==0,"attachment mid-hunt does not invent a start record");
timing.EndHunt(930);timing.Start(TimerKind.Hunt,960);
Check(timing.HuntHistory.Single().SinceHuntEnd==30&&timing.HuntHistory.Single().Incense==null,"next full hunt can use observed end after mid-hunt attachment");
var previousHunt=timing.HuntHistory.Single();
timing.Start(TimerKind.Incense,970,"自动",ignitionUtc.AddSeconds(960));
Check(timing.HuntHistory.Single()==previousHunt&&previousHunt.Incense==null,"ignition during a hunt cannot alter its earlier start snapshot");
timing.EndHunt(980);timing.Start(TimerKind.Hunt,1010,"手动");
Check(timing.HuntHistory.Last().Incense!.Seconds==40&&timing.HuntHistory.Last().SinceHuntEnd==30&&timing.HuntHistory.Last().Source=="手动","ignition during previous hunt is used by next manual hunt");
timing.Cancel(TimerKind.Incense);
Check(timing.HuntHistory.All(r=>r.Incense==null),"cancelling later ignition never assigns it to an earlier hunt");
timing.Start(TimerKind.Incense,1020);timing.Reset();
Check(timing.HuntHistory.Count==0&&timing.LatestIgnition==null,"scene reset removes hunt history and hidden ignition origins");
var tracker=new ObservationTracker();
Check(!tracker.Incense(100,true).Any(),"already-lit item creates no false ignition");
Check(!tracker.Incense(100,false).Any(),"extinguish is not ignition");
Check(tracker.Incense(100,true).Single()=="incense","rising edge");
Check(!tracker.Incense(100,true).Any(),"held lit flag deduplicated");
Check(!tracker.Crucifix(200,2).Any(),"initial crucifix is baseline");
Check(tracker.Crucifix(200,1).Single()=="crucifix","first use");
Check(!tracker.Crucifix(200,1).Any(),"same count deduplicated");
Check(tracker.Crucifix(200,0).Single()=="crucifix","second use");
Check(tracker.Hunt(false)==null,"initial idle");
Check(tracker.Hunt(true)=="hunt_start","hunt transition");
Check(tracker.Hunt(true)==null,"hunt repeated state");
Check(tracker.Hunt(false)=="hunt_end","hunt end");
tracker.Reset();Check(tracker.Hunt(true)=="hunt_observed","mid-hunt attach is marked uncertain");
Check(tracker.Hunt(null)==null,"invalid state ignored");
var m=new FakeMemory();
// Regression: a guest's owner-only AI state stays idle through a networked hunt.
m.Put(0x80000,new byte[512]);m.Int(0x80030,1);m.Byte(0x800F3,0);tracker.Reset();
Check(tracker.Hunt(m.HuntActive(0x80000))==null,"guest idle baseline");
m.Byte(0x800F3,1);
Check(m.Int(0x80030)==1&&tracker.Hunt(m.HuntActive(0x80000))=="hunt_start","guest hunt despite unchanged AI state");
Check(tracker.Hunt(m.HuntActive(0x80000))==null,"guest networked hunt deduplicated");
m.Byte(0x800F3,255);
Check(m.HuntActive(0x80000)==null&&tracker.Hunt(m.HuntActive(0x80000))==null,"invalid flag does not fabricate hunt end");
m.Byte(0x800F3,0);
Check(tracker.Hunt(m.HuntActive(0x80000))=="hunt_end","guest networked hunt end");
Check(m.HuntActive(0x90000)==null,"unreadable hunt flag rejected");
m.Put(0x10000,new byte[64]);m.Long(0x10010,0x20000);m.Int(0x10018,2);
m.Put(0x20000,new byte[80]);m.Long(0x20018,5);m.Long(0x20020,0x30000);m.Long(0x20028,0x40000);m.Long(0x20030,0x50000);
Check(m.List(0x10000).SequenceEqual(new long[]{0x30000,0x40000}),"list length excludes unused capacity");
m.Int(0x10018,-1);Check(m.List(0x10000).Length==0,"negative size rejected");
m.Int(0x10018,6);Check(m.List(0x10000).Length==0,"size beyond capacity rejected");
m.Long(0x20018,90000);Check(m.Array(0x20000).Length==0,"oversized remote arrays rejected");
// Concrete Photon Node<int,PhotonView> has a 16-byte boxed header and a 24-byte array element.
m.Put(0x60000,new byte[256]); m.Long(0x600B0,0x61000);
m.Put(0x61000,new byte[80]); m.Long(0x61028,0x62000);
m.Put(0x62000,new byte[80]); m.Long(0x62000,0x63000);m.Long(0x62018,2);
m.Put(0x63000,new byte[272]);m.Long(0x63040,0x64000);
m.Put(0x64000,new byte[272]);m.Long(0x64080,0x65000);m.Int(0x640F8,40);
m.Put(0x65000,new byte[160]);
foreach(var f in new[]{("Used",16),("Next",20),("Hash",24),("Key",28),("Val",32)}.Select((v,i)=>(v,i)))
{
 long str=0x66000+f.i*256;var bytes=new byte[96];System.Text.Encoding.ASCII.GetBytes(f.v.Item1).CopyTo(bytes,0);m.Put(str,bytes);
 m.Long(0x65000+f.i*32,str);m.Int(0x65000+f.i*32+24,f.v.Item2);
}
m.Byte(0x62020,1);m.Long(0x62030,0x70000);m.Byte(0x62038,0);m.Long(0x62048,0x71000);
Check(m.PhotonViews(0x60000).SequenceEqual(new[]{0x70000L}),"closed generic node layout and freed-slot filtering");
IntPtr block=Marshal.AllocHGlobal(16);
try{Marshal.WriteInt64(block,0x123456789ABCDEF);using var processMemory=new ProcessMemory(Environment.ProcessId);Check(processMemory.Ptr(block.ToInt64())==0x123456789ABCDEF,"Windows VM_READ end-to-end");}
finally{Marshal.FreeHGlobal(block);}
// Speed measurement acceptance scenarios: accurate cadence, bounces, pauses, acceleration and bad reads.
var meter=new FootstepMeter();
Check(!meter.Tap(double.NaN)&&!meter.Tap(-1),"invalid tap time rejected");
for(int i=0;i<5;i++)meter.Tap(10+i*0.5);
Check(meter.Estimate()==null,"fewer than six footfalls withholds speed");
meter.Tap(12.5);
Check(meter.Estimate() is {Stable:true} tapResult && Math.Abs(tapResult.Bpm-120)<0.001 && Math.Abs(tapResult.MetresPerSecond-1.7391304348)<0.00001,"six 120-BPM footfalls produce approximate movement speed");
Check(!meter.Tap(12.55)&&meter.TapCount==6,"bounce does not move origin or add interval");
meter.Tap(13);
Check(Math.Abs(meter.Estimate()!.Bpm-120)<0.001,"cadence remains accurate after bounce");
meter.Tap(20);
Check(meter.TapCount==1&&meter.Estimate()==null,"pause starts new measurement instead of inventing slow speed");
meter.Reset();
for(int i=0;i<6;i++)meter.Tap(30+i*4.9);
Check(meter.Estimate() is {Stable:true} slow && slow.MetresPerSecond<0.21,"slow footfalls remain supported");
meter.Reset();
foreach(double time in new[]{0.0,0.5,1.0,2.0,2.5,3.0})meter.Tap(time);
Check(meter.Estimate() is {Stable:false},"missed footfall is marked unstable");
meter.Reset();
for(int i=0;i<30;i++)meter.Tap(60+i*0.4);
Check(meter.Estimate()!.Intervals==8,"long measurements retain only recent cadence");
Check(!meter.Tap(60)&&meter.TapCount==9,"backwards timestamp cannot corrupt measurement");
meter.Reset();Check(meter.TapCount==0&&meter.Estimate()==null,"manual reset removes estimate");
var speedMemory=new FakeMemory();
speedMemory.Put(0xA0000,new byte[256]);speedMemory.Long(0xA0040,0xA1000);
speedMemory.Put(0xA1000,new byte[64]);speedMemory.Long(0xA1000,0xA2000);speedMemory.Long(0xA1010,0xA4000);
speedMemory.Put(0xA2000,new byte[64]);speedMemory.Long(0xA2010,0xA3000);
var agentName=new byte[96];System.Text.Encoding.ASCII.GetBytes("NavMeshAgent").CopyTo(agentName,0);speedMemory.Put(0xA3000,agentName);
speedMemory.Put(0xA4000,new byte[128]);speedMemory.Int(0xA4050,BitConverter.SingleToInt32Bits(1.7f));
Check(Math.Abs(GhostSpeedMemory.ReadSetting(speedMemory,0xA0000)!.Value-1.7)<0.00001,"validated native speed layout reads metres per second");
speedMemory.Int(0xA4050,BitConverter.SingleToInt32Bits(float.NaN));
Check(GhostSpeedMemory.ReadSetting(speedMemory,0xA0000)==null,"NaN native speed withheld");
speedMemory.Int(0xA4050,BitConverter.SingleToInt32Bits(500f));
Check(GhostSpeedMemory.ReadSetting(speedMemory,0xA0000)==null,"implausible native speed withheld");
speedMemory.Long(0xA1010,0);
Check(GhostSpeedMemory.ReadSetting(speedMemory,0xA0000)==null,"destroyed agent withheld");
Check(GhostSpeedMemory.ReadSetting(speedMemory,0xB0000)==null,"unreadable ghost withheld");
var currentBuild=GameBuild.Find("CBBFAFC1B7CBFDB8BA9495CD1E2689905781BE730013A710690FF5D7A78401D1")!;
Check(GhostSpeedMemory.Supported(currentBuild,GhostSpeedMemory.UnityHash)&&!GhostSpeedMemory.Supported(currentBuild,"unknown"),"automatic speed requires exact engine hash");
Check(SpeedReference.Compare(1.5,100)?.Band==SpeedBand.Slow,"slow reference speed");
Check(SpeedReference.Compare(1.6,100)?.Band==SpeedBand.Normal&&SpeedReference.Compare(1.8,100)?.Band==SpeedBand.Normal,"normal range includes both boundaries");
Check(SpeedReference.Compare(1.9,100)?.Band==SpeedBand.Fast,"fast reference speed");
Check(SpeedReference.Compare(2.55,150)?.Band==SpeedBand.Normal&&SpeedReference.Compare(2.55,100)?.Band==SpeedBand.Fast,"custom difficulty multiplier changes reference only");
Check(SpeedReference.Compare(0.85,50)?.Normalized==1.7,"50 percent normal speed folds to 1.7");
Check(SpeedReference.Compare((double)2.7f,150)?.Band==SpeedBand.Normal,"native float precision cannot flip boundary hint");
Check(SpeedReference.Compare(null,100)==null&&SpeedReference.Compare(double.NaN,100)==null&&SpeedReference.Compare(-1,100)==null,"missing or invalid speeds have no hint");
Check(SpeedReference.Compare(1.7,0)==null,"invalid difficulty factor has no hint");
var octoberBuild=GameBuild.Find("E300EDA993F2479922628F1B44F59E60C156C240F5A07C7289C4BD0FE4B790C8");
Check(octoberBuild is {BuildId:"25811160",LevelRva:0x6413350,PhotonRva:0x6439210,GhostControllerRva:0x6475E38},"October update selects its newly verified entry addresses");
Check(GhostSpeedMemory.Supported(octoberBuild!,GhostSpeedMemory.UnityHash)&&!GhostSpeedMemory.Supported(octoberBuild!,"unknown"),"October speed reader remains gated by exact Unity hash");
var decemberBuild=GameBuild.Find("47FFA8851033A8575CD4DEC5831C3F6007BD66ECDE111B6E7576D76E0F86A4FA")!;
Check(decemberBuild is {BuildId:"27241650",LevelRva:0x6A28108,PhotonRva:0x69A5ED0,GhostControllerRva:0x69E3180},"December entry addresses");
Check(GhostSpeedMemory.Supported(decemberBuild!,GhostSpeedMemory.Unity6Hash),"December paired player");
Check(!GhostSpeedMemory.Supported(octoberBuild!,GhostSpeedMemory.Unity6Hash)&&
      !GhostSpeedMemory.Supported(decemberBuild!,GhostSpeedMemory.UnityHash),"different Unity generations cannot be mixed");
Check(!GhostSpeedMemory.Supported(decemberBuild! with {TransformDataOffset=0x38},GhostSpeedMemory.Unity6Hash),"reject unverified layout");
var patchBuild=GameBuild.Find("45A51A6E8AE592110BE68EB7DB43A1531E741BB116DE5F5AC48142B3B1DFE2B6")!;
Check(patchBuild is {BuildId:"27442193",LevelRva:0x6977C40,PhotonRva:0x68F5208,GhostControllerRva:0x6932A58},"December patch selects its own type entries");
Check(GhostSpeedMemory.Supported(patchBuild!,GhostSpeedMemory.Unity6Hash) &&
      !GhostSpeedMemory.Supported(patchBuild!,GhostSpeedMemory.UnityHash),"December patch requires the matching Unity 6 player");
var gear=new FakeMemory();
gear.Put(0x110000,new byte[0x440]);gear.Put(0x120000,new byte[0x440]);
gear.Byte(0x11028A,1);gear.Int(0x120418,1);gear.Int(0x120410,2);
Check(gear.Flag(0x110000+patchBuild!.IncenseLitOffset)==true && gear.Int(0x120000+patchBuild.CrucifixUsesOffset)==1,"patched equipment uses Unity 6 offsets");
Check(gear.Flag(0x110000+decemberBuild!.IncenseLitOffset)==true && gear.Int(0x120000+decemberBuild.CrucifixUsesOffset)==1,"new equipment fields");
Check(gear.Flag(0x110000+octoberBuild!.IncenseLitOffset)==false && gear.Int(0x120000+octoberBuild.CrucifixUsesOffset)==2,"previous equipment fields");
var movement=new MotionSpeedMeter();
double? observed=null;
for(int i=0;i<=40;i++)observed=movement.Observe(1,new System.Numerics.Vector3((float)(i*0.05*1.7),0,0),i*0.05);
Check(observed is {} normalMotion&&Math.Abs(normalMotion-1.7)<0.001,"motion estimator measures constant travel speed");
for(int i=41;i<=80;i++)observed=movement.Observe(1,new System.Numerics.Vector3((float)(3.4+(i-40)*0.05*3),0,0),i*0.05);
Check(observed is {} fastMotion&&Math.Abs(fastMotion-3)<0.001,"observed speed follows acceleration without reading agent setting");
for(int i=81;i<=110;i++)observed=movement.Observe(1,new System.Numerics.Vector3(9.4f,0,0),i*0.05);
Check(observed==0,"stopped ghost yields zero displacement");
Check(movement.Observe(1,new System.Numerics.Vector3(100,0,0),5.55)==null,"teleport cannot become fast-ghost evidence");
Check(movement.Observe(1,new System.Numerics.Vector3(100,0,0),7)==null,"sampling gap starts new baseline");
Check(movement.Observe(2,new System.Numerics.Vector3(100,0,0),7.05)==null,"new ghost identity cannot reuse old movement");
Check(movement.Observe(2,null,7.1)==null,"missing position invalidates movement window");
Check(movement.Observe(2,new System.Numerics.Vector3(float.NaN,0,0),7.2)==null,"nonfinite coordinates withheld");
movement.Reset();
for(int i=0;i<10;i++)observed=movement.Observe(1,new System.Numerics.Vector3((float)(i*0.05),0,0),i*0.05);
Check(observed==null,"warm-up does not display a premature speed");
var worldMemory=new FakeMemory();
worldMemory.Put(0xB1000,new byte[128]);worldMemory.Long(0xB1000,0xB2000);worldMemory.Long(0xB1010,0xB4000);
worldMemory.Put(0xB2000,new byte[64]);worldMemory.Long(0xB2010,0xB3000);
var transformName=new byte[96];System.Text.Encoding.ASCII.GetBytes("Transform").CopyTo(transformName,0);worldMemory.Put(0xB3000,transformName);
worldMemory.Put(0xB4000,new byte[128]);worldMemory.Long(0xB4038,0xB5000);worldMemory.Int(0xB4040,0);
worldMemory.Put(0xB5000,new byte[64]);worldMemory.Long(0xB5018,0xB6000);worldMemory.Long(0xB5020,0xB7000);
float rootRotation=(float)Math.Sqrt(0.5);
float[] matrixData={1,0,0,0,0,0,0,1,1,1,1,0,10,2,5,0,0,0,rootRotation,rootRotation,2,3,4,0};
var matrixBytes=new byte[96];for(int i=0;i<matrixData.Length;i++)BitConverter.GetBytes(matrixData[i]).CopyTo(matrixBytes,i*4);
worldMemory.Put(0xB6000,matrixBytes);worldMemory.Put(0xB7000,new byte[8]);worldMemory.Int(0xB7000,1);worldMemory.Int(0xB7004,-1);
Check(UnityPositionMemory.Read(worldMemory,0xB1000,octoberBuild.TransformDataOffset) is {} hierarchyPosition&&System.Numerics.Vector3.Distance(hierarchyPosition,new(10,4,5))<0.001,"world position composes parent translation, rotation and scale");
worldMemory.Put(0xB8000,new byte[256]);worldMemory.Long(0xB80B0,0xB1000);
Check(GhostSpeedMemory.ReadPosition(worldMemory,0xB8000,decemberBuild)==null,"Unity 6 never falls back to old pointers");
worldMemory.Long(0xB4028,0xB5000);worldMemory.Int(0xB4030,0);
worldMemory.Int(0xB4040,1);
Check(GhostSpeedMemory.ReadPosition(worldMemory,0xB8000,patchBuild) is {} patchedChild &&
      System.Numerics.Vector3.Distance(patchedChild,new(10,4,5))<0.001,"patched build selects the Unity 6 hierarchy");
Check(GhostSpeedMemory.ReadPosition(worldMemory,0xB8000,decemberBuild) is {} child && System.Numerics.Vector3.Distance(child,new(10,4,5))<0.001,"Unity 6 selects the child while legacy layout selects the root");
Check(UnityPositionMemory.Read(worldMemory,0xB1000,octoberBuild.TransformDataOffset)==new System.Numerics.Vector3(10,2,5),"root position needs no parent transform");
worldMemory.Int(0xB4040,0);worldMemory.Int(0xB7004,0);
Check(UnityPositionMemory.Read(worldMemory,0xB1000,octoberBuild.TransformDataOffset)==null,"cyclic hierarchy rejected");
worldMemory.Int(0xB7004,-1);worldMemory.Int(0xB6040,BitConverter.SingleToInt32Bits(float.NaN));
Check(UnityPositionMemory.Read(worldMemory,0xB1000,octoberBuild.TransformDataOffset)==null,"invalid parent rotation rejected");
worldMemory.Int(0xB4040,65536);
Check(UnityPositionMemory.Read(worldMemory,0xB1000,octoberBuild.TransformDataOffset)==null,"implausible native transform index rejected");
Check(UnityPositionMemory.Read(worldMemory,0xC0000,octoberBuild.TransformDataOffset)==null,"unreadable transform rejected");
// Practice reveal is restricted before identity reads, and cross-checks independently held state.
var practiceBuild=GameBuild.Find("E300EDA993F2479922628F1B44F59E60C156C240F5A07C7289C4BD0FE4B790C8")!;
var noReads=new RejectReads();
Check(GhostPracticeMemory.Read(noReads,practiceBuild,0,0,false,true)==null,"practice disabled performs no identity reads");
Check(GhostPracticeMemory.Read(noReads,practiceBuild,0,0,true,false)==null,"lobby performs no identity reads");
Check(GhostPracticeMemory.Read(noReads,updatedBuild,0,0,true,true)==null,"unverified old build performs no identity reads");
Check(!GhostPracticeMemory.Supported(practiceBuild with {Hash=new string('0',64)}),"practice rejects fabricated build id without exact executable hash");
Check(Enumerable.Range(0,31).Count(i=>GhostPracticeMemory.Name(i)!=null)==30&&GhostPracticeMemory.Name(24)==null,"all thirty real ghost enums mapped; None excluded");
Check(GhostPracticeMemory.Name(-1)==null&&GhostPracticeMemory.Name(31)==null&&GhostPracticeMemory.Name(null)==null,"invalid identities never default to Spirit");
var identityMemory=new FakeMemory();
void IdentityObject(long address,long klass,long nameAt,string name,int size)
{
    identityMemory.Put(address,new byte[size]);identityMemory.Long(address,klass);identityMemory.Long(address+0x10,0x110000);
    identityMemory.Put(klass,new byte[64]);identityMemory.Long(klass+0x10,nameAt);
    var nameBytes=new byte[96];System.Text.Encoding.ASCII.GetBytes(name).CopyTo(nameBytes,0);identityMemory.Put(nameAt,nameBytes);
}
IdentityObject(0xD1000,0xE1000,0xF1000,"GhostController",256);
IdentityObject(0xD2000,0xE2000,0xF2000,"GhostAI",256);
IdentityObject(0xD3000,0xE3000,0xF3000,"GhostInfo",256);
identityMemory.Long(0xD1098,0xD2000);identityMemory.Long(0xD2038,0xD3000);
identityMemory.Int(0xD1028,20);identityMemory.Int(0xD3028,20);
identityMemory.Int(0xD102C,9);identityMemory.Int(0xD302C,9);
Check(GhostPracticeMemory.Read(identityMemory,practiceBuild,0xD1000,0xD2000,true,true)==20,"Mimic reveals true identity rather than imitated Demon");
identityMemory.Int(0xD3028,9);
Check(GhostPracticeMemory.Read(identityMemory,practiceBuild,0xD1000,0xD2000,true,true)==20,"host Mimic keeps original identity while synchronized kind is Demon");
Check(GhostPracticeMemory.Read(identityMemory,patchBuild,0xD1000,0xD2000,true,true)==20,"patched host retains original Mimic identity");
identityMemory.Int(0xD1028,0);identityMemory.Int(0xD3028,6);
Check(GhostPracticeMemory.Read(identityMemory,patchBuild,0xD1000,0xD2000,true,true,false)==6,"patched guest reads synchronized reference");
Check(GhostPracticeMemory.Read(noReads,patchBuild,0,0,false,true)==null,"patched build respects disabled practice");
Check(GhostPracticeMemory.Read(identityMemory,practiceBuild,0xD1000,0xD2000,true,true,false)==6,"guest reads synchronized Mare even when controller kind is default Spirit");
Check(GhostPracticeMemory.Read(identityMemory,practiceBuild,0xD1000,0xD2000,true,true)==null,"host still rejects non-Mimic inconsistent state");
Check(GhostPracticeMemory.Read(identityMemory,decemberBuild,0xD1000,0xD2000,true,true,false)==6,"December guest behavior reference");
Check(GhostPracticeMemory.Read(noReads,decemberBuild,0,0,false,true)==null,"December practice remains opt-in");
identityMemory.Int(0xD1028,6);identityMemory.Int(0xD3028,19);
Check(GhostPracticeMemory.Read(identityMemory,practiceBuild,0xD1000,0xD2000,true,true)==null,"inconsistent controller and info withheld");
identityMemory.Int(0xD1028,24);identityMemory.Int(0xD3028,24);
Check(GhostPracticeMemory.Read(identityMemory,practiceBuild,0xD1000,0xD2000,true,true)==null,"uninitialized None state withheld");
identityMemory.Int(0xD1028,29);identityMemory.Int(0xD3028,29);
Check(GhostPracticeMemory.Read(identityMemory,practiceBuild,0xD1000,0xD2000,true,true)==29&&GhostPracticeMemory.Name(29)=="阿斯旺 Aswang","current Aswang enum mapping is verified");
identityMemory.Long(0xD3010,0);
Check(GhostPracticeMemory.Read(identityMemory,practiceBuild,0xD1000,0xD2000,true,true)==null,"destroyed ghost info cannot retain last identity");
identityMemory.Long(0xD3010,0x110000);identityMemory.Long(0xD1098,0xD4000);
Check(GhostPracticeMemory.Read(identityMemory,practiceBuild,0xD1000,0xD2000,true,true)==null,"controller from another scene rejected");
var practiceState=new GhostPracticeState();practiceState.Observe(2,true,10);
Check(practiceState.Current(true,"单人",11)=="幻影 Phantom","single-player shows fresh real identity");
Check(practiceState.Current(false,"单人",11)==null&&practiceState.Current(false,"客机",11)==null,"off never displays cached identity in either mode");
Check(practiceState.Current(true,"客机",11)=="幻影 Phantom"&&practiceState.Current(true,"主机",11)=="幻影 Phantom","guest and host display valid fresh ghost identity");
Check(practiceState.Current(true,"大厅",11)==null&&practiceState.Current(true,"未知",11)==null,"lobby and unknown roles do not display stale ghost identity");
Check(practiceState.Current(true,"单人",12.5)==null,"stale identity hidden at freshness boundary");
practiceState.Observe(9,false,13);
Check(practiceState.Current(true,"单人",13)==null,"non-investigation payload cannot seed a later display");
practiceState.Observe(2,true,14);practiceState.Clear();
Check(practiceState.Current(true,"单人",14)==null,"scene reset and toggle clear practice state");
Check(GhostPracticeMemory.Name(27)=="奥班博 Obambo","Obambo has the user-confirmed Chinese name at enum 27");
Check(Localization.Translate("客机参考：奥班博 Obambo","en")=="Guest reference: Obambo","English Obambo guest display excludes the Chinese prefix");
Check(Localization.Translate("客机参考：奥班博 Obambo","zh-CN")=="客机参考：奥班博 Obambo","Chinese Obambo name retained");
Check(Localization.Normalize(null)=="zh-CN"&&Localization.Normalize("xx")=="zh-CN"&&Localization.Normalize("EN-us")=="en","language fallback and English locale normalization");
Check(Localization.Translate("客机参考：界灵 Deildegast","en")=="Guest reference: Deildegast","guest disclaimer and corrected ghost name in English");
Check(Localization.Translate("练习鬼种：盲灵 Kormos","en")=="Practice ghost: Kormos","Kormos English without Chinese prefix");
Check(Localization.Translate("猎杀间隔  190.0s\n点燃→猎杀  260.0s","en")=="Hunt interval  190.0s\nIgnition → hunt  260.0s","frozen interval values survive translation");
Check(Localization.Translate("客机参考：界灵 Deildegast","zh-CN")=="客机参考：界灵 Deildegast","Chinese names and reference label preserved");
Check(Localization.Translate("2026-10-12 21:34:56 · 1.70 m/s · F10","en")=="2026-10-12 21:34:56 · 1.70 m/s · F10","numeric measurements timestamps and hotkeys remain intact");
Check(Enumerable.Range(0,31).Select(i=>GhostPracticeMemory.Name(i)).Where(x=>x!=null).All(x=>!System.Text.RegularExpressions.Regex.IsMatch(Localization.Translate(x!,"en"),"[\u4e00-\u9fff]")),"all real ghost display names have English translations");
Console.WriteLine("PASS: "+assertions+" timer, event transition, layout and Windows read-only memory assertions");
sealed class FakeMemory:IReadMemory
{
    readonly Dictionary<long,byte[]> segments=new();
    public void Put(long at,byte[] b)=>segments[at]=b;
    public byte[]? Read(long address,int count){foreach(var p in segments)if(address>=p.Key&&address+count<=p.Key+p.Value.Length)return p.Value.Skip((int)(address-p.Key)).Take(count).ToArray();return null;}
    void Write(long at,byte[] b){foreach(var p in segments)if(at>=p.Key&&at+b.Length<=p.Key+p.Value.Length){System.Array.Copy(b,0,p.Value,(int)(at-p.Key),b.Length);return;}throw new Exception("Fixture write");}
    public void Long(long at,long v)=>Write(at,BitConverter.GetBytes(v));
    public void Int(long at,int v)=>Write(at,BitConverter.GetBytes(v));
    public void Byte(long at,byte v)=>Write(at,new[]{v});
}




sealed class RejectReads:IReadMemory
{
    public byte[]? Read(long address,int count)=>throw new Exception("Identity memory read when practice is disabled or outside investigation");
}
