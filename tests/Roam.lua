-- Synthetic one-second server ticks. Any unlisted read, command or file write is a failure.
local root="mod/Mods/CampfireObserver/ScriptExtender/Lua/"
local id="10000000-0000-4000-8000-000000000000"
local nonce=string.rep("b",32)
local epoch,ms,x,y,region,raw,override=1760000000,10400,0,1,"test-region"
local auth,ch={},{}
local denied,positions=0,0
local function deny(_,name) denied=denied+1;error("illegal call "..name) end
local function flag(key) if auth[key] then return 0 else return 1 end end
Ext={Entity={Get=function(k) assert(k==id);return {ServerCharacter=ch} end},
    Timer={ClockEpoch=function() return epoch end,MonotonicTime=function() return ms end},
    IO=setmetatable({LoadFile=function(file)
        if file~="Campfire/read-roam.txt" then deny(nil,file) end
        if auth.io then error("unavailable") end
        return raw
    end},{__index=deny})}
Osi=setmetatable({
    GetHostCharacter=function() return "avatar_"..(auth.switched and "fake" or id) end,
    GetUserCount=function() return auth.multi and 2 or 1 end,IsGameStateRunning=function() return flag("paused") end,
    IsControlled=function() return flag("unselected") end,CanMove=function() return flag("blocked") end,
    IsOnStage=function() return flag("absent") end,IsDead=function() return 1-flag("dead") end,
    IsInCombat=function() return 1-flag("combat") end,IsInForceTurnBasedMode=function() return 1-flag("turn") end,
    GetPosition=function(k) assert(k==id);positions=positions+1;return x,y,3 end,
    GetRegion=function() return region end
},{__index=deny})
local roam=dofile(root.."Roam.lua")
local function reset()
    roam.Reset()
    auth={};x,y,region,override=0,1,"test-region",nil
    ch={InDialog=false,LevelTransitionPending=false}
end
local function marker(age) return (epoch-(age or 0))..":"..nonce..":867-1:3" end
local function tick(distance,dt)
    x=x+(distance or 0)
    epoch=epoch+1;ms=ms+(dt or 1000)
    raw=override or marker()
    local p={hp=8,max=9,slot=1,phase="free"}
    local d={version=2,perspective=1,roam=1,session="867-1",serial=3,
        party={p,{hp=auth.downed and 0 or 11,max=15,slot=2,phase=auth.unknown and "unknown" or "free"}},
        status=auth.partial and "partial" or "ok",fighting=not not auth.fighting}
    roam.Poll(d,{[id]=p})
    for k in pairs(d) do
        assert((" version perspective roam session serial party status fighting roamAck rest "):find(" "..k.." ",1,true))
    end
    if d.roamAck then assert(d.roamAck==nonce) end
    if d.rest then assert(d.rest:match("^%d+$") and #d.rest<=18 and d.roamAck) end
    return d
end
local function walk()
    assert(tick().roamAck)
    for i=1,4 do assert(not tick(3.5).rest) end
end
local function pause()
    for i=1,3 do assert(not tick().rest) end
    return tick()
end
reset()
for _,r in ipairs({"","1","read","{}","*",marker(-100),marker(6),marker().."\n",marker():gsub("867","999"),
        marker():gsub("b","X"),marker():gsub(":3$",":7"),string.rep("a",120)}) do
    override=r;assert(not tick().roamAck)
end
for _,name in ipairs({"multi","paused","absent","combat","turn","switched","blocked","unselected","dead",
    "io","downed","partial","unknown","fighting"}) do
    reset();auth[name]=true;assert(not tick().roamAck)
end
reset();ch.InDialog=true;assert(not tick().roamAck)
reset();ch.LevelTransitionPending=true;assert(not tick().roamAck)
assert(positions==0)
reset()
for i=1,50 do assert(not tick(i%2==0 and .07 or -.07).rest) end
for i=1,3 do tick(5) end
assert(not pause().rest)
for i=1,4 do tick(3) end
assert(not pause().rest)
for _,case in ipairs({"level","jump","gap","skip","loss","token","reset","vertical","dialog","invalid"}) do
    reset();walk()
    if case=="level" then region="elsewhere"
    elseif case=="jump" then x=x+11
    elseif case=="gap" then ms=ms+4000
    elseif case=="skip" then ms=ms-600
    elseif case=="loss" then override="";tick();override=nil
    elseif case=="token" then nonce=string.rep("c",32)
    elseif case=="reset" then roam.Reset()
    elseif case=="vertical" then y=y+4
    elseif case=="dialog" then ch.InDialog=true;tick();ch.InDialog=false
    elseif case=="invalid" then x=0/0;tick();x=2 end
    assert(not pause().rest,case)
end
reset();walk()
local d=pause();assert(d.rest)
local first=d.rest
for i=1,34 do assert(tick().rest==first) end
for i=1,45 do assert(not tick().rest) end
walk();local second=pause().rest;assert(second and second~=first)
auth.multi=true;assert(not tick().rest);auth.multi=false;assert(not tick().rest)
assert(denied==0)
if arg and arg[1]=="--fixtures" then
    local function json(v)
        if type(v)=="string" then assert(v:match("^[a-z0-9%-]+$"));return '"'..v..'"' end
        if type(v)~="table" then return tostring(v) end
        local parts={}
        if #v>0 then for i=1,#v do parts[i]=json(v[i]) end;return "["..table.concat(parts,",").."]" end
        for k,t in pairs(v) do parts[#parts+1]='"'..k..'":'..json(t) end
        table.sort(parts);return "{"..table.concat(parts,",").."}"
    end
    print(json(d))
end
print("PASS optional exploration pause simulation")
