-- Script Extender and Osiris stubs only. An unlisted query, game command or
-- unexpected file access fails this test even if the caller swallows the error.
local base="mod/Mods/CampfireObserver/ScriptExtender/Lua/"
local function uid(n) return string.format("%08x-8888-4888-8888-000000000000",n) end
local host,other,ordinary,enemy,stranger=uid(1),uid(2),uid(3),uid(4),uid(5)
local fight,weapon=uid(12),uid(13)
local users,chosen,isAvatar,now,epoch=1,other,true,43000,1760000000
local loading,loaded,tick,party,request,answer,battle,writes,lease
local stepTick,advance
local auth,illegal,events,world={},0,{},{}
local calls={position=0,pools=0}
local function deny(_,key) illegal=illegal+1;error("unexpected call "..key) end
local function watch(set) return {Subscribe=function(_,fn) set(fn) end} end
local function id(k) return k:sub(-36):lower() end
local function bool(check) if check then return 1 else return 0 end end
local function seat(k) return world[id(k)] end
local function copy(t)
    if type(t)~="table" then return t end
    local out={}
    for k,v in pairs(t) do out[k]=copy(v) end
    return out
end
local function json(v)
    if type(v)=="string" then return '"'..v:gsub("\\","\\\\"):gsub('"','\\"')..'"' end
    if type(v)~="table" then return tostring(v) end
    local parts={}
    if #v>0 then
        for i=1,#v do parts[i]=json(v[i]) end
        return "["..table.concat(parts,",").."]"
    end
    for key,value in pairs(v) do parts[#parts+1]=json(key)..":"..json(value) end
    table.sort(parts)
    return "{"..table.concat(parts,",").."}"
end
local function resetWorld()
    for n=1,5 do
        world[uid(n)]={Health={Hp=8,MaxHp=12},ServerCharacter={LevelTransitionPending=false,InDialog=false},
            Uuid={EntityUuid=uid(n)},x=0,y=1,z=0,region="field",user=3,
            TurnBased={IsActiveCombatTurn=false,Combat=fight,CanActInCombat=true,RequestedEndTurn=false,TurnActionsCompleted=false},
            ActionResources={Resources={ap={{Amount=1}},move={{Amount=9}}}}}
    end
    world[enemy].x=1.5
    world[host].x=7
    world[other].CustomName={Name="MOCK_SECOND"}
    world[host].CustomName={Name="MOCK_LEAD"}
    users,chosen,isAvatar=1,other,true
    auth={}
end
resetWorld()
local function member(k) return bool(k==host or k==other or k==ordinary) end
local function active(k)
    for _,v in ipairs({host,other,ordinary,enemy,stranger}) do world[v].fighting=true end
    world[k].TurnBased.IsActiveCombatTurn=true
end
Osi=setmetatable({
    GetDisplayName=function() return nil end,
    GetHostCharacter=function() return auth.host or host end,
    DB_PartyMembers={Get=function() return {{host},{other},{ordinary}} end},
    DB_Avatars={Get=function() if isAvatar then return {{host},{other}} end;return {{host}} end},
    GetReservedUserID=function(k) return seat(k).user end,
    GetUserCount=function() return users end,IsGameStateRunning=function() return bool(not auth.busy) end,
    IsPlayer=member,IsPartyMember=member,IsInPartyWith=member,IsSummon=function() return 0 end,
    IsPartyFollower=function(k) return bool(seat(k).follower) end,InSamePartyGroup=function() return 0 end,
    IsInCombat=function(k) return bool(seat(k).fighting) end,
    IsInForceTurnBasedMode=function(k) return bool(seat(k).forced) end,
    IsControlled=function(k) return bool(k==chosen) end,
    IsDead=function(k) return bool(seat(k).dead) end,IsOnStage=function(k) return bool(not seat(k).away) end,
    IsEnemy=function(_,k) return bool(k==enemy and not auth.neutral) end,IsAlly=function() return bool(auth.ally) end,
    IsInvisible=function(k) return bool(seat(k).hidden) end,CanMove=function(k) return bool(not seat(k).blocked) end,
    HasLineOfSight=function(_,k) return bool(not seat(k).wall) end,CanSee=function(_,k) return bool(not seat(k).stealth) end,
    GetDistanceTo=function(a,b) return math.abs(seat(a).x-seat(b).x) end,
    IsCharacter=function(k) return bool(world[k]) end,GetRegion=function(k) return seat(k).region end,
    GetEquippedWeapon=function(k) if not seat(k).disarmed then return weapon end end,
    GetPosition=function(k) calls.position=calls.position+1;local p=seat(k);return p.x,p.y,p.z end
},{__index=deny})
Ext={
    Entity=setmetatable({
        Get=seat,HandleToUuid=function(e) return e.Uuid.EntityUuid end,
        GetEntitiesAroundPosition=function() return {world[host],world[other],world[ordinary]} end
    },{__index=deny}),
    Require=function(name)
        if name~="Perspective.lua" and name~="TurnWatch.lua" and name~="TrailGuide.lua" and name~="Roam.lua" and name~="StepWatch.lua" then deny(nil,name) end
        return dofile(base..name)
    end,
    Timer={ClockEpoch=function() return epoch end,MonotonicTime=function() return now end,
        WaitForRealtime=function(ms,fn)
            if ms==100 then assert(not stepTick);stepTick=fn;return end
            assert(ms==1000);tick=function()
                epoch=epoch+1
                for _=1,10 do
                    now=now+100
                    if advance then advance() end
                    if stepTick then local call=stepTick;stepTick=nil;call() end
                end
                fn()
            end
        end},
    Events={SessionLoading=watch(function(fn) loading=fn end),SessionLoaded=watch(function(fn) loaded=fn end)},
    Osiris={RegisterListener=function(name,arity,when,fn) assert(when=="after");events[name]=fn end},
    Stats={Get=function() return nil end},
    StaticData={Get=function(key,category)
        calls.pools=calls.pools+1;assert(category=="ActionResource")
        if auth.broken then error("missing definitions") end
        if key=="move" then return {Name="Movement"} end
        if key=="ap" or key=="more" then return {Name="ActionPoint"} end
    end},
    IO=setmetatable({
        LoadFile=function(file)
            if file=="Campfire/read-sight.txt" then return request end
            if file=="Campfire/read-roam.txt" then return lease end
            if file=="Campfire/sight.json" then return answer end
            deny(nil,file)
        end,
        SaveFile=function(file,data)
            if file=="Campfire/state.json" then party=data
            elseif file=="Campfire/sight.json" then
                answer=data
                if data~="{}" then writes=writes+1 end
            elseif file=="Campfire/battle.json" then battle=data
            else deny(nil,file) end
            return true
        end
    },{__index=deny}),
    Json={Parse=copy,Stringify=copy}
}
writes=0
if ...=="walk-fixture" then
    return {host=host,other=other,enemy=enemy,guest=ordinary,world=world,auth=auth,watch=watch,json=json,
        choose=function(id) chosen=id end, players=function(total) users=total end,
        attach=function() loading();loaded() end, clock=function(t,s) now=t;epoch=s end,
        marker=function(value) request=value end,
        read=function() assert(illegal==0,"unexpected game call");return party,answer,writes end}
end
local route=arg and arg[1]=="--replay-route"
local journey=arg and arg[1]=="--replay-journey"
local actor=journey and other or ordinary
world[actor].Transform={}
local paths=assert(loadfile("tests/TrailGuide.lua"))("fixture")(actor,world[actor])
local motor=assert(loadfile("tests/StepWatch.lua"))("fixture")()
local function follow()
    assert(party.stepWatch==1 and request:sub(-2)==":2" and stepTick and not motor.active)
    local run=request:match(":([a-f0-9]+):2$")
    local handle=assert(motor:begin(world,actor,run,paths.points,journey and 4 or 1))
    advance=function()
        motor:advance(world,chosen,handle,users==1 and not auth.busy and not seat(actor).fighting)
    end
end
dofile(base.."BootstrapServer.lua")
loading();loaded()
assert(party.turnTrace==1 and party.perspective==1 and party.status=="ok")
for _=1,4 do tick() end
assert(calls.position==0 and calls.pools==0 and writes==0)
-- The cross-process test passes the real desktop's markers, oldest first.
-- Replay the prefix to keep the exact same synthetic world on Lua runtimes
-- without io.read. Only the last heartbeat and receipt go back to the test.
if journey then
    assert(party.trailChoice==1 and paths.paths==0)
    local phases={"roster","view","options","options","proposed","ready","moving","arrived",
        "options","options","proposed","ready","moving","arrived","options","options"}
    for i=2,#arg do
        local n=i-1
        request=arg[i]
        epoch=tonumber(request:match("^(%d+):"))-1
        if n==3 then
            calls.views=0
            Ext.Entity.GetEntitiesAroundPosition=function(pos,r)
                calls.views=calls.views+1
                assert(pos[1]==world[other].x and r==12)
                if pos[1]<0 then return {world[other],world[stranger],world[stranger]} end
                return {world[other]}
            end
        end
        tick()
        local state=answer.status=="route" and answer.evidence.phase or answer.status
        if state=="ready" then follow() end
        assert(writes==n and state==phases[n] and illegal==0,"unexpected trip "..n.." "..tostring(state))
        if n>=3 then
            local out=json(answer)
            assert(not out:find("MOCK") and not out:find("8888%-4888") and not out:find("field")
                and not out:find("goal") and not out:find("position") and not out:find("nodes")
                and not out:find("stranger") and not out:find("seen") and not out:find("ids"))
            assert(paths.paths==paths.freed and not paths.open and paths.violations==0 and paths.hints==0)
        end
        if state=="options" then
            local away=n==9 or n==10
            assert(answer.evidence.band==(away and 3 or 2) and answer.evidence.close==(away and 1 or 0))
        elseif state=="arrived" then
            assert(answer.evidence.view.added==(n==8 and 1 or 0))
            assert(answer.evidence.step.checks==20 and answer.evidence.step.travel==200)
            assert(motor.finished==(n==8 and 1 or 2) and motor.stopped==0 and not motor.active)
        end
        if n==16 then assert(calls.views==14 and paths.paths>=8 and chosen==other) end
    end
    print(json(party))
    if #arg>1 then print(json(answer)) end
    return
end
if route then
    assert(party.routeGuide==1 and party.routeHint==1 and paths.paths==0)
    chosen=ordinary
    local checkClient=assert(loadfile("tests/TrailHint.lua"))("fixture")
    local phases={"roster","view","proposed","ready","moving","moving","arrived"}
    for i=2,#arg do
        local n=i-1
        request=arg[i]
        epoch=tonumber(request:match("^(%d+):"))-1
        if n==3 then
            calls.views=0
            -- One non-party character is always in sight. Another is seen
            -- from the destination only. The host must never be queried.
            Ext.Entity.GetEntitiesAroundPosition=function(pos,r)
                calls.views=calls.views+1
                assert(pos[1]==world[ordinary].x and r==12)
                local group={world[ordinary],world[enemy],world[enemy]}
                if pos[1]>1.5 then group[#group+1]=world[stranger] end
                return group
            end
        end
        tick()
        local state=answer.status=="route" and answer.evidence.phase or answer.status
        if state=="ready" then follow() end
        assert(writes==n and state==phases[n] and illegal==0,"unexpected replay "..n.." "..tostring(state))
        if n>=3 then
            local out=json(answer)
            assert(not out:find("MOCK") and not out:find("8888%-4888") and not out:find("field")
                and not out:find("goal") and not out:find("position") and not out:find("nodes"))
            assert(paths.paths==paths.freed and not paths.open and paths.violations==0)
        end
        if n>=4 and n<=6 then
            assert(paths.hints==n-3 and paths.packet.left==answer.evidence.left)
            checkClient(paths.packet,request,epoch)
        end
        if n==7 then
            checkClient(nil,nil,epoch)
            local v=answer.evidence.view
            assert(answer.evidence.step.checks==30 and answer.evidence.step.travel==200)
            assert(motor.started==1 and motor.finished==1 and motor.stopped==0)
            assert(paths.paths==2 and paths.hints==3 and paths.packet.goal[1]==2 and calls.views==2)
            assert(v.before==1 and v.after==2 and v.added==1 and not v.seen and not v.ids)
        end
    end
    print(json(party))
    if #arg>1 then print(json(answer)) end
    return
end
if arg and arg[1]=="--replay" then
    chosen=ordinary
    for i=2,#arg do
        local n=i-1
        request=arg[i]
        epoch=tonumber(request:match("^(%d+):"))-1
        if n==4 then world[ordinary].x=1.25 end
        if n==6 then active(ordinary) end
        if n==8 then
            events.UsingSpellOnTarget(ordinary,enemy,"Target_MainHandAttack","target","",75)
            events.AttackedBy(enemy,ordinary,ordinary,"Bludgeoning",0,"Attack",75)
            events.MissedBy(enemy,ordinary,ordinary,75)
            events.AttackedBy(enemy,ordinary,ordinary,"Bludgeoning",4,"Attack",75)
            world[ordinary].ActionResources.Resources.ap[1].Amount=0
        end
        tick()
        local expected=n==1 and "roster" or n==2 and "view" or n==6 and "changed" or "trace"
        assert(writes==n and answer.status==expected and illegal==0,"unexpected replay at heartbeat "..n)
        if n>=3 and n~=6 then
            local data=answer.evidence
            if n==4 then assert(data.travel=="moving") end
            if n==5 then assert(data.step.cm==125) end
            if n==7 then assert(data.focus=="active" and not data.step) end
            if n==8 then assert(data.check=="pending") end
            if n==9 then assert(data.strike and data.strike.damage and data.strike.miss and data.strike.zero) end
        end
    end
    print(json(party))
    if #arg>1 then print(json(answer)) end
    return
end
local examples={party=party}
local scope,run,ticket=string.rep("a",32),string.rep("b",32),0
local a,b,c
local function encode(mode,token)
    ticket=ticket+1
    local trial=mode=="t" or mode=="u" or mode=="c" or mode=="d" or mode:match("^[phjq]$")
    local msg=table.concat({epoch,string.format("%032x",ticket),party.session,party.serial,scope,mode,
        mode=="r" and "0" or a,mode=="r" and "0" or trial and c or b},":")
    if token then msg=msg..":"..token end
    return msg
end
local function send(mode,status,token)
    local count=writes
    request=encode(mode,token);tick()
    assert(count+1==writes and answer.status==status,status.." expected in "..mode..", got "..tostring(answer.status))
    assert(answer.ticket==string.format("%032x",ticket))
    return answer
end
local function poll(mode,status)
    local m=send(mode or "w",status or "trace",run)
    local out=json(m)
    assert(not out:find("MOCK") and not out:find("8888%-4888") and not out:find("field") and not out:find("Target_"))
    return m.evidence
end
local function fresh()
    run=string.format("%032x",ticket+20)
end
local r=send("r","roster");examples.roster=r
a,b,c=r.members[1].ref,r.members[2].ref,r.members[3].ref
examples.frame=send("v","view");examples.trial=send("t","view")
for _,raw in ipairs({encode("s"),encode("i"),encode("y","bad"),encode("x",run)..":9",encode("c"),encode("p"),encode("h","bad"),encode("q",run)..":1:2",encode("j",run)..":",
    encode("d",run):gsub("^%d+","123"),encode("c",run):gsub(":c:",":z:")..""}) do
    request=raw;local count=writes;tick();assert(writes==count)
end
users=2;send("c","users",run);users=1
auth.busy=true;send("c","busy",run);auth.busy=false
world[ordinary].ServerCharacter.InDialog=true;send("d","busy",run);world[ordinary].ServerCharacter.InDialog=false
world[ordinary].region="room";send("c","region",run);world[ordinary].region="field"
world[ordinary].forced=true;send("c","busy",run);world[ordinary].forced=false
world[ordinary].hidden=true;assert(poll("c","route").phase=="hidden");world[ordinary].hidden=false
world[ordinary].wall=true;assert(poll("d","route").phase=="hidden");world[ordinary].wall=false
assert(poll("h","route").phase=="expired" and paths.paths==0 and paths.hints==0)
assert(poll("c","route").phase=="proposed")
users=2;send("h","users",run);users=1;assert(poll("h","route").phase=="expired")
assert(poll("d","route").phase=="proposed")
send("v","view");assert(poll("p","route").phase=="expired")
assert(poll("c","route").phase=="proposed")
fresh();assert(poll("p","route").phase=="expired")
assert(paths.paths==3 and paths.freed==3 and paths.violations==0 and paths.hints==0)
assert(party.trailChoice==1)
local otherRef=b
b=c;send("s","unbound",run);b=otherRef
users=2;send("s","users",run);users=1
auth.busy=true;send("s","busy",run);auth.busy=false
local around=Ext.Entity.GetEntitiesAroundPosition
Ext.Entity.GetEntitiesAroundPosition=function() return {world[other],world[enemy]} end
assert(poll("s","route").phase=="danger")
world[enemy].fighting=true;auth.neutral=true
assert(poll("s","route").phase=="danger")
world[enemy].fighting=false;auth.neutral=false
local hostile=Osi.IsEnemy;Osi.IsEnemy=function() return nil end
assert(poll("s","route").phase=="uncertain")
Osi.IsEnemy=hostile
Ext.Entity.GetEntitiesAroundPosition=function() return {} end
assert(poll("s","route").phase=="uncertain")
Ext.Entity.GetEntitiesAroundPosition=around
assert(paths.paths==3 and paths.freed==3 and paths.violations==0 and paths.hints==0)
for _,raw in ipairs({encode("w"),encode("w","abc"),encode("v",run),encode("w",run)..":extra",encode("w",string.rep("a",33))}) do
    request=raw;local count=writes;tick();assert(writes==count)
end
assert(calls.pools==0)
chosen=ordinary
assert(poll("u").focus=="free");examples.ordinary=answer
world[ordinary].x=1
assert(poll("u").travel=="moving")
assert(poll("u").step.cm==100);examples.walk=answer
chosen=other
assert(poll().travel=="watch")
world[other].x=0.24;assert(not poll().step and not poll().step)
world[other].x=0.25;assert(poll().step.cm==25)
fresh();assert(not poll().step);world[other].x=3.25
assert(poll().travel=="moving" and poll().step.cm==300)
examples.free=answer
fresh();poll()
world[other].x=6.26;assert(poll().travel=="far" and poll().travel=="far")
world[other].x=0;poll();poll();poll()
world[other].x=1;world[other].region="elsewhere";assert(poll().travel=="watch")
world[other].x=2;world[other].blocked=true;assert(poll().travel=="blocked")
world[other].blocked=false;assert(not poll().step)
world[other].x=3;chosen=host;assert(poll().focus=="pick")
chosen=other;assert(not poll().step)
world[other].ServerCharacter.InDialog=true;assert(poll().focus=="busy")
world[other].ServerCharacter.InDialog=false;world[other].forced=true;assert(poll().focus=="wait")
world[other].forced=false;world[other].x=0/0;assert(poll().travel=="unknown")
world[other].x=0;world[other].region="field";poll()
world[other].x=1;request=nil;for _=1,3 do tick() end;assert(not poll().step and not poll().step)
users=2;poll(nil,"users");users=1
isAvatar=false;poll(nil,"unbound");isAvatar=true
world[other].user=8;poll(nil,"unbound");world[other].user=3
world[other].follower=true;poll(nil,"unbound");world[other].follower=false
auth.busy=true;poll(nil,"busy");auth.busy=false
resetWorld();active(other);fresh();send("w","changed",run)
assert(party.serial==1 and party.fighting and calls.pools==0)
examples.combat=party
local s=poll();assert(s.focus=="active" and s.travel=="watch" and calls.pools>0)
local function aim(story,target,spell,source)
    events.UsingSpellOnTarget(source or other,target or enemy,spell or "Target_MainHandAttack","target","",story)
end
local function hit(story,points,target,source,owner,cause)
    events.AttackedBy(target or enemy,owner or other,source or other,"Bludgeoning",points,cause or "Attack",story)
end
local function miss(story) events.MissedBy(enemy,other,other,story) end
local function ap(n) world[other].ActionResources.Resources.ap[1].Amount=n end
local function move(n) world[other].ActionResources.Resources.move[1].Amount=n end
world[other].x=1.75;move(7);assert(poll().travel=="moving")
local step=poll().step
assert(step.cm==175 and step.before==900 and step.after==700 and step.combat)
examples.combatWalk=answer
fresh();world[other].x=0;move(0.5);poll();world[other].x=1;poll();assert(poll().travel=="spent")
fresh();resetWorld();active(other);move(1);poll()
world[other].x=1;move(0);world[other].blocked=true;poll();assert(poll().step.after==0)
fresh();resetWorld();active(other);poll()
events.CastSpell(other,"Target_Unrelated","target","",5)
world[other].x=1;assert(not poll().step and not poll().step)
fresh();resetWorld();active(other);poll()
aim(7);hit(7,0);hit(7,4,stranger);hit(8,7);hit(7,9,nil,ordinary);hit(7,7,nil,nil,ordinary)
hit(7,9,nil,nil,nil,"Offhand");hit(7,3,nil,nil,nil,"Passive");hit(7,4,nil,nil,nil,"Surface_Move")
ap(0);assert(poll().check=="pending");examples.pending=answer
local zero=poll()
assert(zero.strike.zero and not zero.strike.damage and not zero.strike.miss and zero.strike.before==1 and zero.strike.after==0)
examples.zero=answer
aim(13);hit(13,3);assert(not poll().strike.damage)
fresh();ap(1);poll();aim(7000005);miss(7000005);hit(7000005,5);ap(0);poll()
local both=poll().strike;assert(both.miss and both.damage and not both.zero)
examples.both=answer
fresh();ap(1);poll();aim(90);miss(90);events.TurnEnded(other);local ended=poll().strike
assert(ended.miss and ended.after==nil and ended.before==1);examples.miss=answer
fresh();poll();aim(91);hit(91,2);ap(0);poll();assert(poll().strike.damage)
examples.damage=answer
fresh();ap(1);poll();aim(92);poll();local only=poll().strike;assert(not only.miss and not only.damage and not only.zero)
examples.only=answer
fresh();poll();aim(93);aim(93,stranger);assert(poll().check=="ambiguous")
aim(93);hit(93,7);assert(poll().check=="ambiguous" and not poll().strike)
examples.ambiguous=answer
fresh();poll();aim(96);aim(96);events.CastSpell(other,"Target_MainHandAttack","target","",96)
hit(96,0);miss(96);hit(96,3);poll()
local mixed=poll().strike;assert(mixed.zero and mixed.miss and mixed.damage)
examples.mixed=answer
fresh();poll();aim(94);aim(95);assert(poll().strike.after==nil)
local cases=0
local function refused(expected,setup,cast)
    resetWorld();active(other);fresh()
    if setup then setup() end
    poll()
    if cast then cast() else aim(99) end
    hit(99,3);miss(99)
    local result=poll()
    assert(result.check==expected and not result.strike,expected.." check, got "..result.check)
    cases=cases+1
end
refused("watch",nil,function() aim(99,nil,nil,host) end)
refused("watch",nil,function() aim(99,nil,"Target_Unrelated") end)
refused("link",nil,function() aim(0) end)
refused("link",nil,function() aim(nil) end)
refused("link",nil,function() aim(1.5) end)
refused("turn",nil,function() events.TurnEnded(other);aim(99) end)
refused("turn",nil,function() chosen=host;aim(99) end)
refused("turn",nil,function() world[other].TurnBased.RequestedEndTurn=true;aim(99) end)
refused("turn",nil,function() world[other].TurnBased.IsActiveCombatTurn=false;aim(99) end)
refused("turn",nil,function() world[other].TurnBased.CanActInCombat=false;aim(99) end)
refused("turn",nil,function() world[other].TurnBased.TurnActionsCompleted=true;aim(99) end)
refused("turn",nil,function() world[other].Health.Hp=0;aim(99) end)
refused("turn",nil,function() world[other].ServerCharacter.InDialog=true;aim(99) end)
refused("unknown",function() auth.broken=true end)
refused("unknown",function() world[other].ActionResources=nil end)
refused("unknown",function() world[other].ActionResources.Resources.more={{Amount=2}} end)
refused("unknown",function() ap(0/0) end)
refused("spent",function() ap(0) end)
refused("weapon",function() world[other].disarmed=true end)
refused("target",nil,function() aim(99,host) end)
refused("target",nil,function() aim(99,ordinary) end)
refused("target",nil,function() aim(99,other) end)
refused("target",nil,function() aim(99,stranger) end)
refused("target",function() world[enemy].dead=true end)
refused("target",function() world[enemy].TurnBased.Combat=uid(88) end)
refused("target",function() auth.neutral=true end)
refused("target",function() auth.ally=true end)
refused("target",function() world[enemy].away=true end)
refused("hidden",function() world[enemy].stealth=true end)
refused("hidden",function() world[enemy].wall=true end)
refused("hidden",function() world[enemy].hidden=true end)
refused("hidden",function() world[enemy].region="different" end)
refused("range",function() world[enemy].x=1.50001 end)
refused("range",function() world[enemy].x=0/0 end)
refused("ambiguous",nil,function() aim(99,stranger);aim(99);aim(99) end)
refused("ambiguous",nil,function() aim(99,nil,"Target_Unrelated");aim(99) end)
refused("ambiguous",nil,function() aim(99);aim(99,nil,"Target_Unrelated");aim(99) end)
refused("ambiguous",nil,function() aim(99);events.CastSpell(other,"Target_Unrelated","target","",99);aim(99) end)
refused("ambiguous",nil,function() events.CastSpell(other,"Target_Unrelated","target","",99);poll();aim(99) end)
refused("hidden",nil,function() world[enemy].wall=true;aim(99);world[enemy].wall=false;aim(99) end)
refused("unknown",nil,function() for n=1,64 do aim(n,stranger) end;aim(99) end)
assert(cases==41)
fresh();resetWorld();active(other);poll();users=2;aim(91);users=1;assert(poll().check=="watch")
fresh();poll();request=nil;for _=1,3 do tick() end;aim(18);assert(poll().check=="watch")
aim(19);assert(poll().check=="pending")
local saved=encode("w",run);request=nil;loading();loaded()
request=saved;tick();assert(answer.status=="changed")
assert(poll().check=="watch")
assert(battle and battle.events and illegal==0,"unexpected calls: "..illegal)
loading();resetWorld();chosen=host;users=1;auth={};request=nil;loaded()
assert(party.roam==1 and not party.roamAck)
local function roam(distance)
    lease=epoch..":"..string.rep("d",32)..":"..party.session..":"..party.serial
    world[host].x=world[host].x+distance
    tick()
end
roam(0)
for i=1,4 do roam(4) end
for i=1,3 do roam(0);assert(party.roamAck and not party.rest) end
roam(0)
assert(party.rest and not json(party):find(host) and not json(party):find("field"))
local positionCount=calls.position
lease=nil;tick();assert(not party.roamAck and not party.rest and positionCount==calls.position and illegal==0)
loading();loaded();assert(not party.rest and illegal==0)
if arg and arg[1]=="--fixtures" then print(json(examples)) end
print("PASS manual action simulation")
