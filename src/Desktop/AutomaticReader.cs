using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using PhasmoTimer;

public sealed class AutomaticReader
{
    string automaticError="";
    readonly Action<BridgeEvent> emit;
    readonly CancellationToken stop;
    readonly ObservationTracker tracker=new();
    readonly MotionSpeedMeter motion=new();
    readonly HashSet<long> incense=new(),crucifixes=new();
    readonly Dictionary<long,string> classes=new();
    string session="",role="未知",detail="等待游戏";
    long sequence,level,lastHuntTicks;
    long nextDiscovery;
    long nextStatus, nextSpeed, nextTraining;
    public volatile bool TrainingEnabled;
    double? ghostSpeed;
    bool speedSupported;
    string speedDetail = "等待调查";
    bool sceneReady,huntReadable;
    public AutomaticReader(Action<BridgeEvent> emit,CancellationToken stop){this.emit=emit;this.stop=stop;}
    void Event(string kind,string why,bool baseline=false)
    {
        emit(new BridgeEvent{Session=session,Sequence=++sequence,Kind=kind,UtcTicks=DateTime.UtcNow.Ticks,Role=role,Detail=why,
            IncenseReady=sceneReady&&incense.Count>0,HuntReady=sceneReady&&huntReadable,CrucifixReady=sceneReady&&crucifixes.Count>0,
            GhostSpeed=ghostSpeed,SpeedDetail=speedDetail,
            AutomaticError=automaticError,Baseline=baseline,PreviousHuntSeconds=kind=="hunt_end"&&lastHuntTicks>0?(DateTime.UtcNow.Ticks-lastHuntTicks)/(double)TimeSpan.TicksPerSecond:0});
    }
    public async Task Run()
    {
        while(!stop.IsCancellationRequested)
        {
            try
            {
                var processes=Process.GetProcessesByName("Phasmophobia");
                using var p=processes.FirstOrDefault();foreach(var other in processes.Skip(1))other.Dispose();
                if(p==null){motion.Reset();ghostSpeed=null;speedDetail="等待游戏；F10 跟脚步敲";sceneReady=false;huntReadable=false;automaticError="";role="未知";Event("status","等待游戏启动；手动计时可用");await Task.Delay(1000,stop);continue;}
                session=Guid.NewGuid().ToString("N");sequence=0;sceneReady=false;huntReadable=false;automaticError="";role="未知";
                Event("status","正在检查游戏版本");
                ProcessModule? module=p.Modules.Cast<ProcessModule>().FirstOrDefault(m=>string.Equals(m.ModuleName,"GameAssembly.dll",StringComparison.OrdinalIgnoreCase));
                if(module==null || string.IsNullOrEmpty(module.FileName)){await Task.Delay(1000,stop);continue;}
                GameBuild? build;
                using(var sha=SHA256.Create())
                using(var stream=File.OpenRead(module.FileName))
                {
                    build=GameBuild.Find(Convert.ToHexString(sha.ComputeHash(stream)));
                    if(build==null)
                    {
                        automaticError="游戏更新后版本尚未适配；自动同步停用，F6 / F7 / F8 手动计时可用。";
                        Event("status",automaticError);
                        while(!p.HasExited&&!stop.IsCancellationRequested){Event("status","游戏版本不匹配，自动同步已停用");await Task.Delay(1000,stop);}
                        continue;
                    }
                }
                Event("status","已识别游戏 Build "+build.BuildId+"；等待进入调查");
                var unity=p.Modules.Cast<ProcessModule>().FirstOrDefault(m=>m.ModuleName=="UnityPlayer.dll");
                speedSupported=false;
                if(unity!=null&&!string.IsNullOrEmpty(unity.FileName))
                {
                    using var sha=SHA256.Create();using var stream=File.OpenRead(unity.FileName);
                    speedSupported=GhostSpeedMemory.Supported(build,Convert.ToHexString(sha.ComputeHash(stream)));
                }
                motion.Reset();ghostSpeed=null;nextSpeed=0;
                using var memory=new ProcessMemory(p.Id);
                long moduleBase=module.BaseAddress.ToInt64();
                level=0;nextDiscovery=0;nextStatus=0;nextTraining=0;tracker.Reset();incense.Clear();crucifixes.Clear();classes.Clear();
                while(!p.HasExited&&!stop.IsCancellationRequested)
                {
                    Sample(memory,moduleBase,build);
                    await Task.Delay(50,stop);
                }
                sceneReady=false;Event("reset","游戏退出");
            }
            catch(OperationCanceledException){return;}
            catch(Exception ex)when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                sceneReady=false;automaticError="自动读取暂不可用："+ex.Message;Event("status",automaticError);
                try{await Task.Delay(1000,stop);}catch(OperationCanceledException){return;}
            }
        }
    }
    string Class(IReadMemory m,long obj)
    {
        if(obj==0)return "";long klass=m.Ptr(obj);
        if(!classes.TryGetValue(klass,out var name)){name=m.Ascii(m.Ptr(klass+0x10));classes[klass]=name;}
        return name;
    }
    void ObserveCandidate(IReadMemory m,long obj)
    {
        if(obj==0)return;
        string name=Class(m,obj);
        if(name=="WhiteSage")incense.Add(obj);
        else if(name=="Crucifix")crucifixes.Add(obj);
    }
    void Discover(IReadMemory m,long photonFields)
    {
        foreach(var ptr in m.List(m.Ptr(level+0xB8)))ObserveCandidate(m,ptr);
        foreach(var ptr in m.List(m.Ptr(level+0xC8)))ObserveCandidate(m,ptr);
        long spawner=m.Ptr(level+0x98);
        foreach(var group in m.Array(m.Ptr(spawner+0x20),128))
            foreach(var socket in m.Array(m.Ptr(group+0x18),128))
                foreach(var tier in m.Array(m.Ptr(socket+0x20),8))ObserveCandidate(m,m.Ptr(tier+0x40));
        // RPC component caches retain equipment references when items are carried away from truck sockets.
        foreach(var view in m.PhotonViews(photonFields))
        {
            foreach(var component in m.Array(m.Ptr(view+0x60),32))ObserveCandidate(m,component);
            foreach(var component in m.List(m.Ptr(view+0x58),32))ObserveCandidate(m,component);
        }
    }
    void Sample(IReadMemory m,long module,GameBuild build)
    {
        long photon=m.StaticFields(module,build.PhotonRva,"PhotonNetwork");
        bool single=photon!=0&&m.Read(photon+0x38,1) is {Length:1} mode&&mode[0]==1;
        long client=m.Ptr(photon+8),localPlayer=m.Ptr(client+0x100),room=m.Ptr(client+0x108);
        int? actor=m.Int(localPlayer+0x18),master=m.Int(room+0x48);
        role=single?"单人":room==0?"大厅":actor>0&&master>0?(actor==master?"主机":"客机"):"未知";
        long fields=m.StaticFields(module,build.LevelRva,"LevelController"),currentLevel=m.Ptr(fields);
        if(currentLevel!=0&&m.Ptr(currentLevel+0x10)==0)currentLevel=0;
        if(currentLevel!=level)
        {
            level=currentLevel;motion.Reset();tracker.Reset();incense.Clear();crucifixes.Clear();classes.Clear();nextDiscovery=0;lastHuntTicks=0;
            Event("reset",level==0?"调查场景退出":"进入新调查场景");
        }
        long ghost=level==0?0:m.Ptr(level+0x40);
        if(ghost==0)
        {
            long ghostFields=m.StaticFields(module,build.GhostControllerRva,"GhostController");
            ghost=m.Ptr(m.Ptr(ghostFields)+0x98);
        }
        sceneReady=level!=0&&ghost!=0&&Class(m,ghost)=="GhostAI";
        huntReadable=false;ghostSpeed=null;
        speedDetail=!speedSupported?"此版本自动测速不可用；F10 跟脚步敲":!sceneReady?"等待调查；F10 跟脚步敲":"等待猎杀；F10 跟脚步敲";
        if(sceneReady)
        {
            if(Stopwatch.GetTimestamp()>=nextDiscovery){Discover(m,photon);nextDiscovery=Stopwatch.GetTimestamp()+Stopwatch.Frequency;}
            bool? hunting=m.HuntActive(ghost);
            huntReadable=hunting.HasValue;
            if(speedSupported && hunting==true)
            {
                var position=GhostSpeedMemory.ReadPosition(m,ghost,build);
                ghostSpeed=motion.Observe(ghost,position,Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency);
                speedDetail=position==null?"位置读取不可用；F10 跟脚步敲":
                    ghostSpeed.HasValue?(ghostSpeed.Value==0?"自动位移 · 暂未移动":"自动位移估算 · 约1秒"):"自动测速采样中";

            }
            if(hunting!=true)motion.Reset();
            if(hunting is not null)
            {
                string? changed=tracker.Hunt(hunting.Value);
                if(changed is "hunt_start" or "hunt_observed"){lastHuntTicks=DateTime.UtcNow.Ticks;Event("hunt_start",changed=="hunt_observed"?"接入时已经猎杀；只记录接入后的时间":"检测到猎杀开始",changed=="hunt_observed");}
                else if(changed=="hunt_end")Event("hunt_end","检测到猎杀结束");
            }
            foreach(long obj in incense.ToArray())
            {
                if(m.Ptr(obj+0x10)==0){incense.Remove(obj);continue;}
                bool? lit=m.Flag(obj+build.IncenseLitOffset);
                if(lit is not null)foreach(var kind in tracker.Incense(obj,lit.Value))Event(kind,"圣木点燃；未检测是否对鬼生效");
            }
            foreach(long obj in crucifixes.ToArray())
            {
                if(m.Ptr(obj+0x10)==0){crucifixes.Remove(obj);continue;}
                int? remaining=m.Int(obj+build.CrucifixUsesOffset);
                if(remaining is >=0 and <=3)foreach(var kind in tracker.Crucifix(obj,remaining.Value))Event(kind,"检测到十字架消耗");
            }
        }
        if(Stopwatch.GetTimestamp()>=nextTraining)
        {
            nextTraining=Stopwatch.GetTimestamp()+Stopwatch.Frequency/2;
            int? identity=null;
            if(TrainingEnabled && sceneReady && GhostPracticeMemory.Supported(build))
            {
                long controller=m.Ptr(m.StaticFields(module,build.GhostControllerRva,"GhostController"));
                identity=GhostPracticeMemory.Read(m,build,controller,ghost,true,true,role!="客机");
            }
            emit(new BridgeEvent{Session=session,Sequence=++sequence,Kind="training",UtcTicks=DateTime.UtcNow.Ticks,
                Role=role,SinglePlayer=single,InInvestigation=sceneReady,TrainingGhostId=identity,AutomaticError=automaticError});
        }
        if(!sceneReady)motion.Reset();
        if(Stopwatch.GetTimestamp()>=nextSpeed)
        {
            nextSpeed=Stopwatch.GetTimestamp()+Stopwatch.Frequency/4;
            Event("speed",speedDetail);
        }
        if(Stopwatch.GetTimestamp()>=nextStatus)
        {
            nextStatus=Stopwatch.GetTimestamp()+Stopwatch.Frequency;
            detail=!sceneReady?"等待进入调查；手动计时可用":"只读同步中：圣木 "+incense.Count+" / 十字架 "+crucifixes.Count+"；采样间隔 50ms，准确性待实测";
            Event("status",detail);
        }
    }
}
