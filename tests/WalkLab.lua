-- Stand-in for the game only. The planner, server, client, packet parser
-- and (in the native loop) the SDL virtual joystick are the delivered code.
local function create(bundle)
    local base=bundle or "mod/Mods/CampfireObserver/ScriptExtender/Lua/"
    local sim=assert(loadfile("tests/TurnWatch.lua"))("walk-fixture")
    local actor,hero=sim.world[sim.other],sim.world[sim.host]
    sim.world[sim.guest].x=5
    local lastWire,packet,message,check,heartbeat,clientLoad
    local player={Active=true,IsPlayer=true,InDialog=false,Climbing=false,Airborne=false,RemovingFromLevel=false,
        InputController={Active=true,IsInSelectorMode_M=false,IsMouseHold=false,IsMouseHoldMoving=false,IsMousePressed=false}}
    local game={IsPaused=false,IsRotating=false,IsSnapping=false,SelectMode=false,FollowTarget=actor}
    local inv={1,0,0,0,0,0.6,-0.8,0,0,0.8,0.6,0,0,0,0,1}
    local camera={Camera={Active=true,AcceptsInput=true,UseSplitScreenFov=false,
        Controller={Camera={InvViewMatrix=inv}}},GameCameraBehavior=game}
    local q={sim=sim,actor=actor,hero=hero,player=player,game=game,camera=camera,inv=inv,
        now=43000,epoch=1760000000,seen=0,written=0,count=0,delivered=0}
    actor.Transform={}
    actor.ClientCharacter=player
    function actor:GetNetId() return 72 end
    function hero:GetNetId() return 25 end
    function Osi.GetCurrentCharacter(user) assert(user==3);return q.wrong and sim.host or sim.other end
    local paths=assert(loadfile("tests/TrailGuide.lua"))("fixture")(sim.other,actor)
    q.paths=paths
    Ext.Entity.GetEntitiesAroundPosition=function(pos,r)
        if q.raw and q.raw:find(":v:") and pos[1]==hero.x and pos[3]==hero.z then return {hero} end
        assert(pos[1]==actor.x and pos[3]==actor.z and r==12,"stale observer centre")
        if q.unsafe then return {actor,sim.world[sim.enemy]} end
        if q.incomplete then return {} end
        return {actor}
    end
    Ext.Entity.GetAllEntitiesWithComponent=function(name)
        assert(name=="Camera")
        return q.double and {camera,camera} or {camera}
    end
    Ext.Timer.WaitForRealtime=function(delay,callback)
        if delay==1000 then assert(not heartbeat);heartbeat=callback
        elseif delay==50 then assert(not check);check=callback
        else error("unexpected timer "..delay) end
    end
    function q.time(t,epoch) q.now=t;q.epoch=epoch or q.epoch;sim.clock(t,q.epoch) end
    function q.permission(value) q.raw=value;sim.marker(value) end
    local function event(raw) message({Channel="Campfire.Walk.1",Payload=raw}) end
    q.event=event
    local copy=Ext.Json.Stringify
    Ext.Json.Stringify=function(data)
        if type(data)=="table" and data.kind and data.seat then packet=copy(data);return "packet" end
        return copy(data)
    end
    Ext.Json.Parse=function(raw)
        if raw=="packet" then return copy(packet) end
        return copy(raw)
    end
    Ext.Utils={GetGameState=function() return q.loading and "Loading" or "Running" end}
    Ext.ClientNet={IsHost=function() return not q.remote end}
    Ext.ServerNet.PostMessageToClient=function(id,channel,raw)
        assert(id==sim.other and channel=="Campfire.Walk.1" and raw=="packet")
        q.delivered=q.delivered+1
        q.packet=packet
        if not q.lost then event(raw) end
    end
    local original=Ext.IO.SaveFile
    Ext.IO.SaveFile=function(file,data)
        if file~="Campfire/stride.txt" then return original(file,data) end
        assert(#data<81 and data:match("^CW1 [a-f0-9]+ %d+ [KDPXZCBHV] %-?%d+ %-?%d+!$"))
        q.written=q.written+1
        lastWire=data
        if q.emit then q.emit(data) end
        return true
    end
    Ext.Require=function(name)
        assert(name:match("^%a+%.lua$"))
        local ref=dofile(base..name)
        if name=="Perspective.lua" and not bundle then
            ref.Guide.Pilot=dofile("lab/walk/WalkServer.lua")
        end
        return ref
    end
    dofile(base.."BootstrapServer.lua")
    sim.attach()
    local state=sim.read()
    assert(state.status=="ok" and state.walkLab==1 and state.stepWatch==1 and state.trailChoice==1)
    Ext.Events.NetMessage=sim.watch(function(fn) message=fn end)
    Ext.Events.SessionLoading=sim.watch(function(fn) clientLoad=fn end)
    Ext.Events.SessionLoaded=sim.watch(function() end)
    if bundle then dofile(base.."BootstrapClient.lua") else dofile("lab/walk/WalkClient.lua") end
    assert(clientLoad and message)
    q.clientLoad=clientLoad
    function q.poll(raw)
        q.permission(raw)
        local fn=assert(heartbeat);heartbeat=nil;fn()
        local data,answer,total=sim.read()
        if q.seen~=total then
            assert(total==q.seen+1);q.seen=total
            return data,answer
        end
        return data
    end
    function q.tick()
        local fn=check
        if fn then check=nil;fn() end
        assert(paths.paths==paths.freed and paths.violations==0 and not paths.open)
        sim.read()
    end
    function q.walk(dt,x,y)
        -- Integrate the two measured stick axes in the mock world, with a
        -- small dead zone. No destination or game path is visible here.
        if math.sqrt(x*x+y*y)<0.25 then return end
        local rx,rz=inv[1],inv[3]
        local fx,fz=inv[5]/0.8,inv[7]/0.8
        local k=dt*0.0038
        actor.x=actor.x+k*(rx*x-fx*y)
        actor.z=actor.z+k*(rz*x-fz*y)
    end
    function q.command()
        if not lastWire then return end
        local kind,x,y=lastWire:match(" ([KDPXZCBHV]) (%-?%d+) (%-?%d+)!$")
        return kind,tonumber(x),tonumber(y),lastWire
    end
    function q.bump(dt)
        q.time(q.now+(dt or 50));q.tick()
        return q.command()
    end
    return q
end
if ...=="fixture" then return create end

local function setup(change)
    local q=create(arg and arg[1]=="--bundle" and arg[2] or nil)
    local state=q.sim.read()
    local scope=string.rep("a",32)
    local run=string.rep("b",32)
    local me,other="0","0"
    local ticket=0
    function q.make(mode,suffix)
        ticket=ticket+1
        return table.concat({q.epoch,string.format("%032x",ticket),state.session,state.serial,scope,mode,me,other},":")
            ..(mode=="r" and "" or ":"..run)..(suffix or "")
    end
    function q.ask(mode,expected,suffix)
        local _,answer=q.poll(q.make(mode,suffix))
        if not expected then assert(not answer);return end
        local out=answer and (answer.evidence or answer)
        local actual=out and (out.phase or out.status)
        assert(actual==expected,mode.." expected "..expected.." got "..tostring(actual))
        if answer.evidence then
            local json=q.sim.json(answer.evidence)
            assert(not json:match("8888") and not json:match("goal") and not json:match("position")
                and not json:match("seat") and not json:match("speed") and not json:match("points"))
        end
        return out
    end
    local list=q.ask("r","roster")
    for _,item in ipairs(list.members) do
        if item.host then me=item.ref elseif item.avatar then other=item.ref end
    end
    assert(#me==24 and #other==24)
    if change then change(q) end
    q.ask("s","options");q.ask("i","options")
    if q.beforePlan then q.beforePlan(q) end
    q.plan=q.ask("y",q.planExpected or "proposed")
    return q
end
local function arm(change)
    local q=setup(change)
    q.ask("j","ready",":3")
    assert(q.bump()=="P","no live direction")
    return q
end
local function stop(set,reason,again)
    local q=arm()
    set(q)
    assert(("XBHV"):find(q.bump(),1,true),"no stop on "..reason)
    local delivered=q.written
    q.bump();q.bump()
    assert(delivered==q.written)
    q.ask("j",reason,":3")
    q.ask("j",again or "expired",":3")
end
local function check()
    local q=setup()
    for _,mode in ipairs({"p","q","x","y","a","s","i","h","r"}) do q.ask(mode,nil,":3") end
    assert(not q.command())
    q.ask("j","ready",":3")
    q.ask("j","expired",":2")
    assert(not q.command())
    q=setup();q.ask("j","ready",":4")
    for i=1,10 do
        local k,x,y=q.bump()
        assert(k=="K" and x==0 and y==0 and q.packet.speed==0 and q.packet.x==0 and q.packet.z==0)
    end
    q.ask("j","expired",":3");assert(q.command()=="X")
    q=arm();q.ask("j","expired",":4");assert(q.command()=="X")
    q=setup();q.ask("j","ready",":4");q.bump();q.actor.x=-0.09;assert(q.bump()=="V")
    q=setup();q.ask("j","ready",":4");q.bump();q.game.IsPaused=true;assert(q.bump()=="C")
    q=setup();q.ask("j","ready",":4");q.bump();q.packet.kind="P"
    q.packet.x=1;q.packet.speed=350;q.packet.stamp=q.now+50
    q.time(q.packet.stamp);q.event("packet");assert(q.command()=="X")
    q=setup();q.wrong=true;q.ask("j","unavailable",":3");assert(q.delivered==0)
    q=setup();q.actor.GetNetId=function() return 0 end;q.ask("j","unavailable",":3")
    -- A path with the same endpoint and the same length can take the
    -- opposite side of a hazard. Do not arm it after a different preview.
    local function corner(z)
        return function(p)
            table.insert(p.Nodes,2,{Position={p.target[1]/2,1,z}})
            return true
        end
    end
    q=setup(function(s)
        s.paths.find=corner(-0.32)
        s.beforePlan=function() s.paths.find=corner(0.32) end
        s.planExpected="changed"
    end)
    q.ask("j","expired",":3");assert(q.delivered==0)
    q=setup(function(s) s.paths.find=corner(0.32) end)
    q.paths.find=corner(-0.32)
    q.ask("j","changed",":3");assert(q.delivered==0)
    q=setup();q.paths.find=corner(0)
    q.ask("j","ready",":3");assert(q.bump()=="P")
    q=setup();q.actor.x=0.08;q.ask("j","changed",":3");assert(q.delivered==0)
    local snapshot={"changed","busy","expired","busy","busy","region","expired","unbound","expired","unbound","expired","expired","expired"}
    for index,test in ipairs({
        function(s) s.actor.fighting=true end,
        function(s) s.actor.forced=true end,
        function(s) s.hero.x=8 end,
        function(s) s.actor.ServerCharacter.InDialog=true end,
        function(s) s.actor.Health.Hp=0 end,
        function(s) s.actor.region="other" end,
        function(s) s.actor.blocked=true end,
        function(s) s.actor.follower=true end,
        function(s) s.wrong=true end,
        function(s) s.actor.user=4 end,
        function(s) s.sim.choose(s.sim.host) end,
        function(s) s.actor.GetNetId=function() return 28 end end,
        function() Osi.InSamePartyGroup=function() return 1 end end
    }) do
        local nextResult=snapshot[index]
        stop(test,nextResult=="expired" and (index==7 and "blocked" or "changed") or nextResult,nextResult)
    end
    stop(function(s)
        Osi.InSamePartyGroup=function(_,id) return id==s.sim.guest and 1 or 0 end
    end,"changed")
    stop(function(s)
        Osi.DB_Avatars.Get=function() return {{s.sim.host}} end
    end,"unbound","unbound")
    stop(function(s) s.unsafe=true end,"danger")
    stop(function(s) s.sim.world[s.sim.guest].x=-0.4 end,"blocked")
    stop(function(s)
        s.unsafe=true;s.sim.auth.neutral=true
        s.sim.world[s.sim.enemy].x=-0.6
    end,"blocked")
    q=arm()
    q.sim.world[q.sim.guest].x=-0.45;q.sim.world[q.sim.guest].z=0.85
    assert(q.bump()=="P","allow someone outside the corridor")
    q.sim.world[q.sim.guest].z=0.6
    assert(q.bump()=="B","stop when they step across")
    stop(function(s) s.incomplete=true end,"uncertain")
    stop(function(s) s.actor.z=0.24 end,"offcourse")
    stop(function(s) s.actor.x=-0.4 end,"unproven")
    stop(function(s)
        s.paths.tile=function(t,p) if p[1]<-0.5 and p[3]>0.18 then t.GroundSurface="Fire" end;return t end
    end,"blocked")
    stop(function(s)
        s.paths.tile=function(t,p) if p[1]<-0.78 then t.Flags.WalkBlockCharacter=true end;return t end
    end,"blocked")
    q=arm();q.permission("bad");assert(q.bump()=="X")
    q=arm();q.permission(nil);q.bump();q.bump();q.bump();q.bump();assert(q.bump()=="X")
    q=arm();assert(q.bump(155)=="X");q.ask("j","unproven",":3")
    q=arm();q.sim.players(2);local writes=q.written;q.bump()
    assert(q.written==writes,"no data to another user")
    q=arm();q.actor.x=-0.09
    for _=1,14 do q.bump() end
    assert(q.command()=="X");q.ask("j","stalled",":3")
    for _,bad in ipairs({
        function(s) s.game.FollowTarget=s.hero end,
        function(s) s.game.IsPaused=true end,
        function(s) s.game.IsRotating=true end,
        function(s) s.game.TacticalMode=true end,
        function(s) s.inv[1]=0 end,
        function(s) s.inv[1]=0.5 end,
        function(s) s.inv[7]=0.8 end,
        function(s) s.inv[5]=0.9 end,
        function(s) s.inv[7]=0/0 end,
        function(s) s.inv[1],s.inv[3],s.inv[5],s.inv[7]=0,1,0.8,0 end,
        function(s) s.camera.Camera.Active=false end,
        function(s) s.camera.Camera.UseSplitScreenFov=true end,
        function(s) s.player.InputController.RunningTask={TaskType="Spell"} end,
        function(s) s.player.InputController.IsMouseHold=true end,
        function(s) s.player.InputController.IsMouseHoldMoving=true end,
        function(s) s.player.InputController.IsMousePressed=nil end,
        function(s) s.player.InputController.Active=false end,
        function(s) s.player.Airborne=true end,
        function(s) s.remote=true end,
        function(s) s.loading=true end,
        function(s) s.double=true end
    }) do
        q=arm();bad(q);assert(("XC"):find(q.bump(),1,true))
        local n=q.written;q.bump();assert(q.written==n)
    end
    q=arm()
    for i=1,3 do
        local a=math.rad(i*2)
        q.inv[1],q.inv[3],q.inv[5],q.inv[7]=math.cos(a),math.sin(a),0.8*math.sin(a),-0.8*math.cos(a)
        assert(q.bump()==(i==3 and "C" or "P"),"cumulative camera rotation")
    end
    q=arm();q.event("packet");assert(q.command()=="X","replayed sample")
    q=arm();q.clientLoad();assert(q.command()=="X")
    q=arm();q.packet.speed=1000;q.time(q.now+50);q.packet.stamp=q.now;q.event("packet");assert(q.command()=="X")
    for i=0,7 do
        local angle=i*math.pi/4
        q=arm(function(s)
            local c,z=math.cos(angle),math.sin(angle)
            s.inv[1],s.inv[3],s.inv[5],s.inv[7]=c,z,0.8*z,-0.8*c
            s.player.InputController.RunningTask={TaskType=2}
        end)
        local k,x,y=q.command()
        assert(k=="P" and math.abs(x+450*math.cos(angle))<1 and math.abs(y-450*math.sin(angle))<1)
        assert(q.hero.x==7 and q.hero.z==0)
    end
    for scene=1,4 do
        q=arm(function(s)
            if scene==2 then
                s.paths.find=function(p)
                    table.insert(p.Nodes,2,{Position={-1,1,0.32}})
                    return true
                end
            elseif scene==3 or scene==4 then
                s.paths.tile=function(t,p)
                    if p[1]<-1.1 and (math.abs(p[3])<0.15 or scene==4 and p[3]<0) then t.Flags.Door=true end
                    return t
                end
            end
        end)
        if scene>=3 then assert(q.plan.bend==(scene==3 and 32 or -32)) end
        local moving=false
        for i=1,80 do
            local k,x,y=q.command()
            assert(k=="P" or k=="D" or k=="Z","unexpected stop "..scene.."/"..i)
            if (k=="D" or k=="P") and i>5 then q.walk(50,x/1000,y/1000) end
            q.bump()
            if i%20==0 then
                if moving and q.command()=="Z" and i>=60 then
                    local done=q.ask("j","arrived",":3")
                    assert(done.step.travel>135 and done.step.travel<240 and done.view.added==0)
                    assert(q.hero.x==7 and q.hero.z==0 and done.left<=24)
                    moving="done"
                    break
                end
                q.ask("j","moving",":3")
                moving=true
            end
        end
        assert(moving=="done")
    end
end
check()
print("PASS guarded walking simulation")
