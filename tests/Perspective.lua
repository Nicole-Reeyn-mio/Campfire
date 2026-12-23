-- Synthetic game callbacks only. A --fixtures flag emits compact JSON for the desktop contract test.
local base="mod/Mods/CampfireObserver/ScriptExtender/Lua/"
local function id(n) return string.format("%08x-1111-4111-8111-000000000000",n) end
local host, companion, teammate, spare, summon = id(1),id(4),id(2),id(3),id(5)
local targetA, targetB, shared, wall, hidden, dead, far, elsewhere, stealth = id(6),id(7),id(8),id(9),id(10),id(11),id(12),id(13),id(14)
local loading, loaded, tick, heartbeat, request, answer, writes
local now, ms, polls = 1760000000, 41000, 0
local users, selected, chained, hostNow, busy = 1, host, false, host, false
local candidates, members = {host,companion,summon},{host,companion,teammate,summon}
local all, world, calls = {},{},{}
local function add(k,label,x,z,region)
    world[k]={Uuid={EntityUuid=k},Health={Hp=10,MaxHp=12},ServerCharacter={InDialog=false,LevelTransitionPending=false},
        CustomName={Name=label},x=x,z=z,region=region or "field",user=2}
    all[#all+1]=world[k]
end
add(host,"MOCK_LEAD",0,0)
add(companion,"MOCK_PAIR",18,0)
add(teammate,"MOCK_PARTY",8,1)
add(summon,"MOCK_SUMMON",9,0)
add(targetA,"MOCK_A",3,0)
add(targetB,"MOCK_B",19,0)
add(shared,"MOCK_BOTH",10,0)
add(wall,"MOCK_BLOCKED",3,1)
add(hidden,"MOCK_HIDDEN",3,3)
add(dead,"MOCK_DEAD",4,4)
add(far,"MOCK_FAR",40,0)
add(elsewhere,"MOCK_OTHER_REGION",10,0,"cave")
add(stealth,"MOCK_SNEAKING",16,0)
world[wall].blocked=true
world[hidden].invisible=true
world[dead].dead=true
world[stealth].sneaking=true

local function rows(list)
    local r={}
    for _,k in ipairs(list) do r[#r+1]={"S_Test_" .. k:upper()} end
    return r
end
local function party(k)
    for _,v in ipairs(members) do if k==v then return 1 end end
    return 0
end
local function watch(set) return {Subscribe=function(_,fn) set(fn) end} end
local function dist(k,v)
    local a,b=world[k],world[v]
    return math.sqrt((a.x-b.x)^2+(a.z-b.z)^2)
end
local function copy(t)
    if type(t)~="table" then return t end
    local r={}
    for k,v in pairs(t) do r[k]=copy(v) end
    return r
end
local function onDisk(path,value)
    if path=="Campfire/state.json" then heartbeat=value
    elseif path=="Campfire/sight.json" then answer=value;writes=writes+1
    elseif path~="Campfire/battle.json" then error("unexpected write "..path) end
    return true
end
writes=0
local strict=true
Ext={
    Entity={
        Get=function(k) return world[k:sub(-36):lower()] end,
        GetEntitiesAroundPosition=function(pos,rad,characters,items)
            assert(rad==12 and characters and not items and pos[2]==1)
            calls[#calls+1]=pos[1]
            -- Include deliberately extraneous targets. The mod has to apply reality checks.
            return all
        end,
        HandleToUuid=function(entity) return entity.Uuid.EntityUuid end
    },
    Require=function(file) assert(file=="Perspective.lua");return dofile(base..file) end,
    Json={Stringify=copy,Parse=copy},
    IO={
        LoadFile=function(path)
            if path=="Campfire/read-sight.txt" then polls=polls+1;return request end
            if path=="Campfire/sight.json" then return answer end
            error("unexpected read "..path)
        end,
        SaveFile=onDisk
    },
    Timer={
        ClockEpoch=function() return now end,MonotonicTime=function() return ms end,
        WaitForRealtime=function(delay,fn)
            assert(delay==1000)
            tick=function() now=now+1;ms=ms+1000;fn() end
        end
    },
    Events={SessionLoading=watch(function(fn) loading=fn end),SessionLoaded=watch(function(fn) loaded=fn end)},
    Osiris={RegisterListener=function() end}
}
Osi={
    GetHostCharacter=function() return hostNow end,
    DB_PartyMembers={Get=function() return rows(members) end},
    DB_Avatars={Get=function() return rows(candidates) end},
    GetUserCount=function() return users end,
    GetReservedUserID=function(k) return world[k].user end,
    IsGameStateRunning=function() return busy and 0 or 1 end,
    IsControlled=function(k) return k==selected and 1 or 0 end,
    IsInForceTurnBasedMode=function(k) return world[k:sub(-36):lower()].forced and 1 or 0 end,
    IsInCombat=function(k) return world[k:sub(-36):lower()].fighting and 1 or 0 end,
    IsPlayer=party,IsPartyMember=party,IsInPartyWith=party,
    IsSummon=function(k) return k==summon and 1 or 0 end,
    IsPartyFollower=function(k) return world[k].follower and 1 or 0 end,
    IsDead=function(k) return world[k].dead and 1 or 0 end,
    IsOnStage=function(k) return world[k].absent and 0 or 1 end,
    IsInvisible=function(k) return world[k].invisible and 1 or 0 end,
    IsCharacter=function(k) return world[k] and 1 or 0 end,
    InSamePartyGroup=function(k,v) assert(k==host and (v==companion or v==teammate));return chained and 1 or 0 end,
    GetPosition=function(k) local obj=world[k];return obj.x,1,obj.z end,
    GetDistanceTo=dist,
    GetRegion=function(k) return world[k].region end,
    HasLineOfSight=function(_,k) return world[k].blocked and 0 or 1 end,
    CanSee=function(observer,k)
        if strict then assert(observer==host or observer==companion or observer==teammate) end
        if world[k].sneaking or world[k].blindTo==observer then return 0 end
        return 1
    end
}
dofile(base.."BootstrapServer.lua")
loading();loaded()
assert(heartbeat.perspective==1 and heartbeat.status=="ok")
assert(not request and not answer and #calls==0 and polls==1)
local salt, nextTicket = string.rep("a",32),0
local function marker(mode,main,second,epoch,session,serial)
    nextTicket=nextTicket+1
    return table.concat({epoch or now,string.format("%032x",nextTicket),session or heartbeat.session,
        serial or heartbeat.serial,salt,mode,main or "0",second or "0"},":")
end
local function send(raw, status)
    local before=writes
    request=raw;tick()
    assert(writes==before+1,"missing or duplicate response")
    assert(answer.status==status,"expected "..status.." but got "..tostring(answer.status))
    assert(answer.ticket==string.format("%032x",nextTicket) and answer.version==1)
    return answer
end
local function skip(raw)
    local before=writes
    request=raw;tick()
    assert(writes==before,"unexpected response")
end
skip("not-a-command")
skip(string.rep("a",200))
skip(marker("r",nil,nil,now-9))
skip(marker("r",nil,nil,now+10))
skip(marker("x"))
skip(marker("r",string.rep("a",24),string.rep("b",24)))
skip(marker("v",string.rep("a",24),string.rep("a",24)))
skip(marker("r").."\nanything")
assert(#calls==0)
-- No request is consumed if the matching heartbeat failed to reach disk.
Ext.IO.SaveFile=function(path,value) if path=="Campfire/state.json" then return false end;return onDisk(path,value) end
local blockedWrite=marker("r")
skip(blockedWrite)
Ext.IO.SaveFile=onDisk
local retried=send(blockedWrite,"roster")
assert(retried.members[1].host and #calls==0)
Ext.IO.SaveFile=function(path,value) if path=="Campfire/sight.json" then return false end;return onDisk(path,value) end
local blockedReply=marker("r")
skip(blockedReply)
Ext.IO.SaveFile=onDisk
assert(send(blockedReply,"roster").members[1].host)
local people=send(marker("r"),"roster")
assert(#people.members==3 and people.members[1].host and not people.members[2].host)
assert(people.members[1].selected and people.members[3].label=="MOCK_PAIR")
assert(people.members[3].slot==3 and not people.members[3].selected)
assert(people.members[1].avatar and not people.members[2].avatar and people.members[3].avatar)
assert(#calls==0)
skip(request)
local a,b=people.members[1].ref,people.members[3].ref
assert(a~=b and #a==24 and #b==24)
local function view(status,mode) return send(marker(mode or "v",a,b),status or "view") end
local frame=view()
assert(#calls==2 and calls[1]==0 and calls[2]==18)
assert(frame.gap==180 and not frame.linked and frame.sameRegion)
assert(frame.mine.count==2 and frame.theirs.count==2 and not frame.mine.partial and not frame.theirs.partial)
assert(frame.mine.seen[1].dm==30 and frame.theirs.seen[1].dm==10)
assert(frame.mine.seen[2].ref==frame.theirs.seen[2].ref and frame.mine.seen[1].ref~=frame.theirs.seen[1].ref)
local function privacy(data,allowNames)
    for k,v in pairs(data) do
        assert(k~="pos" and k~="id" and k~="region" and k~="x" and k~="user")
        if type(v)=="table" then privacy(v,allowNames) end
        if type(v)=="string" then
            assert(not v:match("%x%x%x%x%x%x%x%x%-%x%x%x%x%-") and not v:find("field"))
            if not allowNames then assert(not v:find("MOCK")) end
        end
    end
end
privacy(frame,false);privacy(heartbeat,false);privacy(people,true)
local named=view("view","n")
privacy(named,true)
assert(named.mine.seen[1].label=="MOCK_A" and named.theirs.seen[1].label=="MOCK_B")
assert(named.mine.seen[2].label=="MOCK_BOTH" and named.theirs.seen[2].label=="MOCK_BOTH")
local examples={party=heartbeat,roster=people,frame=frame,named=named,scope=salt}
local third=people.members[2].ref
local sampled=#calls
local verified=view("verified","k")
assert(not verified.mine and not verified.theirs and not verified.gap and not verified.linked)
assert(verified.main.ref==a and verified.other.ref==b and #calls==sampled)
privacy(verified,false)
examples.verified=verified
send(marker("k",a,third),"unbound")
users=2;view("users","k");users=1
world[companion].ServerCharacter.LevelTransitionPending=true;view("busy","k");world[companion].ServerCharacter.LevelTransitionPending=false
world[companion].ServerCharacter.InDialog=true;view("busy","k");world[companion].ServerCharacter.InDialog=false
world[companion].follower=true;view("unbound","k");world[companion].follower=false
assert(#calls==sampled)
send(marker("v",a,third),"unbound")
send(marker("n",a,third),"unbound")
send(marker("t",a,b),"unbound")
local trial=send(marker("t",a,third),"view")
privacy(trial,false)
assert(not trial.other.avatar and trial.other.slot==2 and trial.main.avatar and not trial.mutual)
examples.trial=trial
local original=frame.theirs.seen[1].ref
selected=companion
-- A journey fixture exercises both the engine-side selectors and the C# report.
-- Only the companion moves. The wall keeps a close encounter from becoming a meeting.
world[shared].blindTo=companion
world[companion].x=23
examples.corner=view()
assert(examples.corner.theirs.count==1 and examples.corner.theirs.seen[1].ref==original)
world[shared].blindTo=nil
world[companion].x=2
world[host].blocked=true
examples.blocked=view()
assert(not examples.blocked.mutual and examples.blocked.gap==20)
world[host].blocked=nil
examples.meet=view()
assert(examples.meet.mutual and not examples.meet.linked)
world[companion].x=18
chained=true
local locked=view()
assert(locked.main.ref==a and locked.other.ref==b and locked.linked and locked.theirs.seen[1].ref==original)
assert(not locked.mutual)
world[companion].x=7.999;assert(view().gap==79)
world[companion].x=8;assert(view().gap==80)
world[companion].x=3.01;assert(not view().mutual)
world[companion].x=3;assert(view().mutual)
world[host].blindTo=companion;assert(not view().mutual);world[host].blindTo=nil
world[companion].invisible=true;assert(not view().mutual);world[companion].invisible=nil
world[host].blocked=true;assert(not view().mutual);world[host].blocked=nil
world[companion].x=18
world[targetA].x=3.01;assert(view().mine.seen[1].dm==31)
world[targetA].x=8.01;assert(view().mine.seen[1].dm==81)
world[targetA].x=12;assert(view().mine.seen[2].dm==120)
world[targetA].x=12.01;assert(view().mine.count==1)
world[targetA].x=3
-- Move the second observer along a 36 m path in half-metre increments.
-- Independently compute membership from distances for three public dummies.
-- Duplicates, walls, a sneaking actor, other regions and a corpse never qualify.
for step=-20,52 do
    local x=step/2
    world[companion].x=x
    local check=view("view","n")
    assert(check.mine.count==2 and check.mine.seen[1].label=="MOCK_A" and check.mine.seen[2].label=="MOCK_BOTH")
    local expected,count={},0
    for name,location in pairs({MOCK_A=3,MOCK_B=19,MOCK_BOTH=10}) do
        local meters=math.abs(location-x)
        if meters<=12 then expected[name]=meters*10;count=count+1 end
    end
    assert(check.theirs.count==count and check.mutual==(math.abs(x)<=3) and not check.theirs.partial)
    local last=-1
    for _,person in ipairs(check.theirs.seen or {}) do
        assert(expected[person.label]==person.dm and person.dm>=last)
        expected[person.label]=nil
        last=person.dm
    end
    assert(next(expected)==nil)
end
world[companion].x=18
world[shared].blindTo=companion
assert(view().theirs.count==1)
world[shared].blindTo=nil
world[companion].region="else"
local different=view()
assert(not different.sameRegion and not different.gap and different.theirs.count==0 and not different.theirs.seen)
world[companion].region="field"
local before=#calls
users=2;view("users");users=1
busy=true;view("busy");busy=false
world[companion].ServerCharacter.InDialog=true;view("busy");world[companion].ServerCharacter.InDialog=false
world[companion].absent=true;view("busy");world[companion].absent=false
world[companion].Health.Hp=0;view("busy");world[companion].Health.Hp=10
world[companion].forced=true;view("busy");world[companion].forced=false
world[companion].user=-65536;view("unbound");world[companion].user=2
world[host].user=-65536;view("host");world[host].user=2
local saved=Osi.InSamePartyGroup
Osi.InSamePartyGroup=function() return nil end;view("group");Osi.InSamePartyGroup=saved
candidates={host,summon};view("unbound");candidates={host,companion,summon}
hostNow=companion;view("unbound");hostNow=host
send(marker("v",b,a),"unbound")
send(marker("v",a,b,nil,nil,4),"changed")
send(marker("v",a,b,nil,"900-7"),"changed")
assert(before==#calls)
local oldScope=salt
salt=string.rep("b",32)
view("unbound")
salt=oldScope
local oldCan=Osi.CanSee
Osi.CanSee=function() return nil end
local unknown=view()
assert(unknown.theirs.count==0 and unknown.mine.partial and unknown.theirs.partial)
Osi.CanSee=oldCan
local originalAll=all
local byHandle=Ext.Entity.HandleToUuid
Ext.Entity.HandleToUuid=function() error("no handle converter") end
local fallback=view()
assert(fallback.theirs.count==2 and fallback.theirs.seen[1].ref==original)
Ext.Entity.HandleToUuid=byHandle
all={}
local noGrid=view()
assert(noGrid.mine.partial and noGrid.theirs.partial and not noGrid.theirs.seen)
all={world[targetA],world[targetA],world[targetB],world[shared],{}}
local limited=view()
assert(limited.mine.count==2 and limited.mine.partial and limited.theirs.count==2)
all=originalAll
local originalPosition=world[host].x
world[host].x=0/0;view("position");world[host].x=originalPosition
local around=Ext.Entity.GetEntitiesAroundPosition
Ext.Entity.GetEntitiesAroundPosition=function() return nil end;view("spatial");Ext.Entity.GetEntitiesAroundPosition=around
local stale=marker("v",a,b)
add(spare,"MOCK_PAIR",5,3)
members={spare,companion,host,summon,teammate}
candidates={host,companion,spare,summon}
request=stale;loading();loaded()
assert(answer.status=="changed")
local rebound=view()
assert(rebound.main.ref==a and rebound.other.ref==b and rebound.other.slot==4 and rebound.theirs.seen[1].ref~=original)
examples.reloaded=heartbeat;examples.rebound=rebound
members={host,teammate,spare}
view("unbound")
assert(#send(marker("r"),"roster").members==3)
members={host,companion}
world[companion].fighting=true;tick();view("busy");world[companion].fighting=false;tick()
assert(heartbeat.serial==1)
for j=1,110 do add(id(40+j),"extra",1,0) end
local crowd=view()
assert(crowd.mine.count==12 and crowd.mine.partial and crowd.theirs.partial)
local savedTick=tick
for _=1,7 do tick() end
assert(answer=="{}" and heartbeat.status=="ok")
send(marker("r"),"roster")
answer={ticket="some-other-receipt"}
for _=1,7 do tick() end
assert(answer.ticket=="some-other-receipt")
request=nil
loading();loaded()
local count=polls;savedTick();assert(count==polls)
-- Pure fixture emitter; no host files, native handles or game content.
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
if arg and arg[1]=="--fixtures" then print(json(examples)) end
print("PASS perspective simulation")
