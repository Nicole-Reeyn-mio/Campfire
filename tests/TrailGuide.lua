-- A small deterministic engine substitute for the path and replay tests.
-- It accepts queries on the chosen member only. No world-changing API exists.
local function fixture(actor,entity)
    local q={paths=0,freed=0,finds=0,tiles=0,violations=0,hints=0}
    local function requireCall(ok)
        if not ok then q.violations=q.violations+1;error("unexpected engine call") end
    end
    local function copy(p) return {p[1],p[2],p[3]} end
    local function tile(pos)
        q.tiles=q.tiles+1
        local t={GroundSurface="None",CloudSurface="None",Flags={WalkBlock=false,WalkBlockCharacter=false},ExtraFlags={Chasm=false}}
        if q.tile then return q.tile(t,pos) end
        return t
    end
    local function allocate(e,target)
        requireCall(e==entity and e.Transform and not q.open)
        if q.noHandle then return nil end
        local p={SourceOriginal={entity.x,entity.y,entity.z},target=copy(target),AoOPositions={},Climbing=false,HasLimitNode=false}
        function p:UsePlayerWeighting(a,b) requireCall(a and b);self.weighted=true end
        q.open=p;q.paths=q.paths+1
        return p
    end
    local function find(p)
        requireCall(p==q.open and p.CanUsePortals==false and p.CanUseCombatPortals==false and p.CanUseLadders==false
            and p.WorldClimbType==0 and p.WorldDropType==0 and p.CloseEnoughMax==0 and p.CloseEnoughMin==0 and p.weighted)
        q.finds=q.finds+1
        p.Nodes={{Position=copy(p.SourceOriginal)},{Position=copy(p.target)}}
        p.SearchComplete=true;p.GoalFound=true
        if q.find then return q.find(p) end
        return true
    end
    local function release(p)
        requireCall(p==q.open)
        q.freed=q.freed+1;q.open=nil
        -- The test engine can follow the last verified route in its own world.
        q.points={}
        if p.Nodes then for i,n in ipairs(p.Nodes) do
            if n.Position then q.points[i]=copy(n.Position) end
        end end
        -- Poison every path-owned reference. Even a later tick must work
        -- without reusing node arrays, proxy handles or transient vectors.
        if p.Nodes then for _,node in ipairs(p.Nodes) do if node.Position then node.Position[1]=9999 end end end
        p.SourceOriginal[1]=9999
        if q.releaseFails then error("no release") end
    end
    Ext.Level={BeginPathfindingImmediate=allocate,FindPath=find,ReleasePath=release,
        GetTileDebugInfo=tile, GetHeightsAt=function() return q.heights or {entity.y} end}
    Ext.ServerNet={IsHost=function() return not q.remote end,
        PostMessageToClient=function(who,channel,text)
            requireCall(who==actor and channel=="Campfire.Guide.1")
            q.hints=q.hints+1;q.packet=text
        end}
    return q
end
if ...=="fixture" then return fixture end

local path="mod/Mods/CampfireObserver/ScriptExtender/Lua/TrailGuide.lua"
local now,visible,selected,mobile,group,users=1000,true,true,true,0,1
local hero={id="main",seat={slot=1,avatar=true}}
local friend={id="actor",seat={slot=2,avatar=false}}
local state={session="1000-1",serial=0,status="ok",fighting=false}
local data={session=state.session,serial=0,scope=string.rep("a",32),run=string.rep("b",32)}
local e={Transform={},ServerCharacter={},x=10,y=1,z=7}
local lead={16,1,7}
local illegal=0
local function unexpected(_,name) illegal=illegal+1;error("forbidden "..name) end
Osi=setmetatable({InSamePartyGroup=function() return group end,IsInvisible=function() return 0 end,
    CanSee=function() return visible and 1 or 0 end,HasLineOfSight=function() return 1 end,
    IsControlled=function(id) assert(id=="actor");return selected and 1 or 0 end,
    CanMove=function(id) assert(id=="actor");return mobile and 1 or 0 end,GetUserCount=function() return users end},{__index=unexpected})
Ext={Timer={MonotonicTime=function() return now end,ClockEpoch=function() return 1760000000 end},
    Json={Stringify=function(body) return body end}, Entity={Get=function(id) if id==friend.id then return e end end},
    IO=setmetatable({},{__index=unexpected})}
assert(not dofile(path).Ready)
local q=fixture(friend.id,e)
local guide=dofile(path)
assert(guide.Ready and guide.Hints and q.paths==0)
local samples,glance=0,nil
local function sample(mode,expected,elapsed)
    data.mode=mode
    now=now+(elapsed or 1000)
    guide.Expire(state)
    local out=guide.Poll(data,hero,friend,lead,{e.x,e.y,e.z},"field",function()
        samples=samples+1
        return glance()
    end)
    assert(out.phase==expected,mode.." expected "..expected..", got "..tostring(out.phase))
    assert(not q.open and q.paths==q.freed and q.violations==0 and illegal==0)
    local allowed={phase=true,reach=true,toward=true,length=true,moved=true,left=true,linked=true,bend=true}
    if expected=="options" then
        allowed={phase=true,band=true,close=true,mid=true,far=true,approach=true,depart=true}
        for key in pairs(allowed) do assert(out[key]~=nil,key) end
    end
    for k,v in pairs(out) do
        assert(allowed[k] and type(v)~="table" or k=="view" and expected=="arrived" and (mode=="j" or mode=="q"))
    end
    return out
end
sample("p","expired")
local first=sample("c","proposed")
assert(first.reach==200 and first.length==200 and first.left==200 and first.moved==0 and first.toward and not first.linked)
assert(q.paths==1 and q.hints==0)
selected=false;sample("p","pick");assert(q.paths==1)
selected=true;sample("p","ready");assert(q.paths==2 and q.hints==0)
e.x=10.9;local moving=sample("p","moving")
assert(moving.moved==90 and moving.left==110)
e.x=12.1;sample("p","moving")
assert(sample("p","arrived").left==10 and q.hints==0)
sample("p","expired")
e.x=10
local out=sample("d","proposed")
assert(not out.toward and q.hints==0)
sample("h","ready")
assert(q.hints==1 and q.packet.goal[1]==8 and q.packet.goal[3]==7 and q.packet.slot==2)
users=2;sample("h","ready");users=1;q.remote=true;sample("h","ready");q.remote=false
assert(q.hints==1)
sample("p","expired")
group=1;assert(sample("c","proposed").linked);group=0;sample("p","changed")
sample("c","proposed");lead[1]=17;sample("p","changed");lead[1]=16
sample("c","proposed");e.x=10.3;sample("p","changed");e.x=10
sample("d","proposed");sample("h","expired",20001)
sample("c","proposed");sample("p","ready");sample("p","expired",2601)
sample("c","proposed");sample("p","ready")
for _=1,30 do sample("p","ready") end
sample("p","expired")
sample("c","proposed");data.run="different";sample("h","expired");data.run=string.rep("b",32)
sample("c","proposed");friend.seat.avatar=true;sample("p","expired")
sample("a","proposed");friend.seat.slot=4;sample("p","expired");friend.seat.slot=2
sample("b","proposed");sample("p","ready");selected=false;sample("p","changed");selected=true
sample("a","proposed");sample("p","ready");e.x=11.1;sample("p","moving");sample("p","short")
e.x=10;sample("a","proposed");sample("p","ready");e.x=10.22;sample("p","ready")
e.x=10.28;sample("p","moving");sample("p","short")
e.x=10;sample("a","proposed");sample("p","ready");e.z=8;sample("p","offcourse");e.z=7
sample("a","proposed");state.fighting=true;guide.Expire(state);state.fighting=false;sample("p","expired")
sample("a","proposed");state.session="1100-2";guide.Expire(state);state.session=data.session;sample("p","expired")
sample("a","proposed");guide.Reset();sample("h","expired")
local calls=q.paths
visible=false;sample("a","hidden");visible=true
mobile=false;sample("a","blocked");mobile=true
lead[1]=12;sample("a","near")
lead[1]=10;sample("b","range")
lead[1]=23;sample("b","range")
lead[1]=16;lead[2]=9;sample("a","range");lead[2]=1
q.heights={1,1.2};sample("b","blocked")
q.heights={-1,6};sample("a","blocked");q.heights=nil
assert(calls==q.paths and q.hints==1)
q.noHandle=true;sample("a","unavailable");q.noHandle=false
q.releaseFails=true;sample("a","unavailable");q.releaseFails=false
q.find=function() error("unavailable") end
sample("a","unavailable")
q.find=function(p) return p.target[1]<12 end
assert(sample("a","proposed").reach==125)
-- Try no more than six real paths. Both straight lines take priority.
for i,angle in ipairs({32,-32,48,-48}) do
    local start=q.paths
    q.find=function() return q.paths-start==i+2 end
    local side=sample("a","proposed")
    assert(side.bend==angle and q.paths==start+i+2 and side.reach==(i<=2 and 185 or 165))
    q.find=nil
    assert(sample("p","ready").bend==angle)
    local pos=q.points[#q.points]
    assert((pos[3]-e.z)*angle>0 and pos[1]>e.x+0.9)
end
q.tile=function(t,p) if math.abs(p[3]-7)<0.1 and math.abs(p[1]-10)>0.55 then t.Flags.Blocker=true end;return t end
assert(sample("b","proposed").bend==32)
assert(q.points[2][1]<e.x and q.points[2][3]<e.z)
q.tile=nil
local cost=q.paths
q.find=function() return false end
sample("a","blocked");assert(q.paths==cost+6 and not q.open)
q.find=function(p) p.Nodes={p.Nodes[2],{Position={11,1,7.4}},p.Nodes[1]};return true end
assert(sample("a","proposed").length>200)
q.find=function() return false end
sample("p","blocked")
sample("p","expired")
for _,alter in ipairs({
    function(p) p.GoalFound=false end,function(p) p.SearchComplete=false end,function(p) p.HasLimitNode=true end,
    function(p) p.Climbing=true end,function(p) p.AoOPositions={{Distance=1}} end,
    function(p) p.Nodes={} end,function(p) p.Nodes[2].Position[1]=10.6 end,
    function(p) p.Nodes[2].Portal={IsAlive=function() return true end} end,
    function(p) p.SourceOriginal[1]=11 end,function(p) table.insert(p.Nodes,2,{Position={11,1,9}}) end,
    function(p) table.insert(p.Nodes,2,{Position={11,1.65,7}}) end
}) do
    q.find=function(p) alter(p);return true end
    sample("a","blocked")
end
q.find=nil
for _,alter in ipairs({
    function(t) t.Flags.Door=true end,function(t) t.Flags.WalkBlockCharacter=true end,
    function(t) t.Flags.Portal=true end,function(t) t.ExtraFlags.Chasm=true end,
    function(t) t.ExtraFlags.Ledge=true end,function(t) t.GroundSurface="Fire" end,
    function(t) t.GroundSurface={Label="Fire"} end,function(t) t.CloudSurface=99 end,
    function(t) t.CloudSurface="Cloud" end,function(t) t.Flags.Trap=true end,
    function(t,p) if p[1]<11 then t.Flags.WalkBlock=true end end
}) do
    q.tile=function(t,p) alter(t,p);return t end
    local denied=sample("a","blocked")
    assert(next(denied,"phase")==nil)
end
q.tile=nil
q.tile=function(t) t.GroundSurface={Label="None"};return t end
sample("a","proposed")
q.tile=nil
sample("a","proposed");sample("p","ready")
q.tile=function(t) t.Flags.Door=true;return t end;sample("p","blocked")
q.tile=function(t) t.CloudSurface=0;return t end
sample("a","proposed");sample("p","ready")
q.tile=function(t,position) if position[1]<11.1 and position[1]>10.9 then t.GroundSurface="Fire" end;return t end
sample("p","blocked");sample("p","expired")
q.tile=nil
sample("a","proposed");sample("p","ready")
q.heights={};sample("p","blocked");q.heights=nil
q.tile=nil
assert(samples==0)
local function views(mode,callback,expected)
    samples=0;glance=callback;e.x=10
    sample("a","proposed");selected=false;sample(mode,"pick");assert(samples==0)
    selected=true;sample(mode,"ready");sample(mode,"ready");assert(samples==1)
    e.x=11;sample(mode,"moving");e.x=12;sample(mode,"moving")
    assert(samples==1)
    local final=sample(mode,"arrived").view
    assert(samples==expected)
    return final
end
assert(views("j",function() error("no query") end,1).partial)
assert(views("j",function() if samples==1 then return {count=0,ids={}} end end,2).partial)
local counts=views("j",function()
    return {count=2,ids=samples==1 and {a=true,b=true} or {b=true,c=true}}
end,2)
assert(counts.before==2 and counts.after==2 and counts.added==1 and q.hints==1)
local same=views("q",function() return {count=1,ids={a=true}} end,2)
assert(same.added==0 and q.hints==5)
samples=0;e.x=10;sample("a","proposed");sample("j","ready");sample("q","expired");assert(samples==1)
samples=0;e.x=10;sample("a","proposed");sample("j","ready");e.x=11;sample("j","moving")
assert(not sample("j","short").view and samples==1)
-- Only an unlinked avatar can offer choices. Any local change invalidates
-- the entire offer, even if the total number in sight has not changed.
local scene
glance=function() return scene end
local function clear()
    scene={count=1,ids={one=true},bands={one=2},close=0,mid=1,far=0}
end
clear()
e.x=10
assert(guide.Decisions)
sample("i","expired")
friend.seat.avatar=false;sample("s","changed");friend.seat.avatar=true
group=1;sample("s","linked");group=0
scene.alert=true;sample("s","danger");clear()
scene.bands=nil;sample("s","uncertain");clear()
scene=nil;sample("s","uncertain");clear()
local choices=sample("s","options")
assert(choices.approach and choices.depart and choices.band==2 and choices.mid==1 and choices.close+choices.far==0)
sample("i","options",55000);sample("x","expired",5001)
sample("s","options");clear();scene.bands={two=2};scene.ids={two=true};sample("i","changed");sample("y","expired");clear()
sample("s","options");clear();scene.bands.one=1;sample("x","changed");clear()
sample("s","options");scene.alert=true;sample("i","danger");clear()
sample("s","options");e.x=10.2;sample("i","changed");e.x=10
sample("s","options");lead[1]=16.2;sample("y","changed");lead[1]=16
sample("s","options");data.run=string.rep("e",32);sample("i","expired")
sample("s","options");state.fighting=true;guide.Expire(state);state.fighting=false;sample("x","expired")
sample("s","options");group=1;sample("i","linked");group=0
sample("s","options");q.tile=function(t) t.Flags.Trap=true;return t end;sample("x","blocked");q.tile=nil
lead[1]=12;choices=sample("s","options");assert(choices.band==1 and choices.depart and not choices.approach)
sample("x","blocked")
lead[1]=20;choices=sample("s","options");assert(choices.band==3 and choices.approach and not choices.depart)
sample("y","blocked");lead[1]=16
lead[1]=22;lead[2]=1.5;sample("s","range");lead[1]=16;lead[2]=1
sample("s","options");sample("i","options");assert(sample("y","proposed").toward==false);sample("p","expired")
sample("s","options");sample("x","proposed");selected=false;sample("j","pick");selected=true
scene.alert=true;sample("j","danger");clear()
sample("s","options");sample("y","proposed");sample("j","ready");e.x=9;sample("j","moving")
scene.alert=true;sample("j","danger");clear();e.x=10
sample("s","options");sample("i","options");assert(sample("x","proposed").toward);sample("j","ready")
e.x=11;sample("j","moving")
scene={count=2,ids={one=true,two=true},bands={one=1,two=3},close=1,mid=0,far=1}
e.x=12;sample("j","moving");local endView=sample("j","arrived").view
assert(endView.before==1 and endView.after==2 and endView.added==1)
sample("x","expired")
sample("f","expired")
sample("s","options");selected=false;sample("i","changed");selected=true
local function landing()
    clear();e.x=10;data.run=string.rep("a",32)
    sample("s","options");sample("x","proposed");sample("j","ready")
    e.x=12;sample("j","moving");sample("j","arrived")
    data.run=string.rep("b",32)
end
landing();sample("f","options");sample("i","options");data.run=string.rep("c",32);sample("f","expired")
landing();data.run=string.rep("a",32);sample("f","expired")
landing();sample("f","expired",8001)
landing();selected=false;sample("f","changed");selected=true
landing();data.scope=string.rep("9",32);sample("f","expired");data.scope=string.rep("a",32)
landing();friend.seat.slot=3;sample("f","expired");friend.seat.slot=2
landing();e.x=11.7;sample("f","changed")
landing();lead[1]=16.5;sample("f","changed");lead[1]=16
landing();clear();scene.bands={intruder=2};scene.ids={intruder=true};sample("f","changed")
landing();scene.alert=true;sample("f","danger")
landing();state.fighting=true;guide.Expire(state);state.fighting=false;sample("f","expired")
landing();guide.Reset();sample("f","expired")
assert(q.paths>30 and q.paths==q.freed and q.finds==q.paths and illegal==0)
print("PASS native guide simulation")
