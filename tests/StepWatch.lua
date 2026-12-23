-- Test-only engine. It can move a table in a synthetic world, never a game
-- object. The driver follows the copied points from the verified path query.
local function driver()
    local used={}
    local control={started=0,finished=0,stopped=0}
    function control:begin(world,actor,request,points,speed)
        if self.active or not actor or not world[actor] or used[request] or not request or
            not points or #points<2 or #points>24 or speed<=0 or speed>5 then return end
        local length=0
        local source=world[actor]
        if source.x~=points[1][1] or source.y~=points[1][2] or source.z~=points[1][3] then return end
        local nodes={}
        for i,p in ipairs(points) do
            nodes[i]={p[1],p[2],p[3]}
            if i>1 then
                local a=points[i-1]
                length=length+math.sqrt((p[1]-a[1])^2+(p[2]-a[2])^2+(p[3]-a[3])^2)
            end
        end
        if not (length>=1 and length<=3) then return end
        self.started=self.started+1
        local handle={}
        used[request]=true
        self.active={id=actor,entity=source,points=nodes,next=2,handle=handle,speed=speed}
        return handle
    end
    function control:cancel(handle)
        if not self.active or handle~=self.active.handle then return false end
        self.active=nil;self.stopped=self.stopped+1;return true
    end
    function control:advance(world,actor,handle,permit)
        local a=self.active
        if not a or a.handle~=handle then return end
        local e=world[actor]
        if not permit or a.id~=actor or e~=a.entity then self:cancel(handle);return end
        local remaining=a.speed/10
        while remaining>0 and a.next<=#a.points do
            local p=a.points[a.next]
            local dx,dy,dz=p[1]-e.x,p[2]-e.y,p[3]-e.z
            local distance=math.sqrt(dx^2+dy^2+dz^2)
            if distance<=remaining+0.000001 then
                e.x,e.y,e.z=p[1],p[2],p[3]
                a.next=a.next+1
                remaining=remaining-distance
            else
                local k=remaining/distance
                e.x,e.y,e.z=e.x+k*dx,e.y+k*dy,e.z+k*dz
                remaining=0
            end
        end
        if a.next>#a.points then self.finished=self.finished+1;self.active=nil end
    end
    return control
end
if ...=="fixture" then return driver end
local base="mod/Mods/CampfireObserver/ScriptExtender/Lua/"
local state,now,epoch,raw,scheduled,world,fault,reads,bad
local function unexpected(_,key) bad=bad+1;error("unexpected call "..key) end
local function reset()
    fault={};world={};bad=0;reads=0;now=5000;epoch=1760000000;scheduled=nil
    for _,id in ipairs({"hero","actor"}) do
        world[id]={x=id=="hero" and 5 or 0,y=1,z=0,Transform={},Health={Hp=10},
            ServerCharacter={InDialog=false,LevelTransitionPending=false}}
    end
    state={session="5-1",serial=0,scope=string.rep("a",32),run=string.rep("b",32),
        main=string.rep("c",24),other=string.rep("d",24),mode="j",step=true}
    raw=table.concat({epoch,string.rep("e",32),state.session,0,state.scope,state.mode,state.main,state.other,state.run,"2"},":")
end
reset()
Ext={
    Timer={MonotonicTime=function() return now end,ClockEpoch=function() return epoch end,
        WaitForRealtime=function(delay,fn) assert(delay==100 and not scheduled);scheduled=fn end},
    IO=setmetatable({LoadFile=function(path) assert(path=="Campfire/read-sight.txt");return raw end},{__index=unexpected}),
    Entity={Get=function(id) return world[id] end},
    Require=function(name) assert(name=="StepWatch.lua");return dofile(base..name) end
}
local function flag(value) if value then return 1 else return 0 end end
Osi=setmetatable({
    GetHostCharacter=function() return "hero" end,
    IsControlled=function(id) return flag(id=="actor" and not fault.selected) end,
    InSamePartyGroup=function() return flag(fault.linked) end,
    IsGameStateRunning=function() return flag(not fault.loading) end,
    GetUserCount=function() return fault.users or 1 end,
    IsDead=function() return flag(fault.dead) end,IsOnStage=function() return flag(not fault.absent) end,
    IsInCombat=function() return flag(fault.battle) end,IsInForceTurnBasedMode=function() return flag(fault.turn) end,
    GetRegion=function(id) return fault.region and id or "field" end,
    GetPosition=function(id) reads=reads+1;local p=world[id];return p.x,p.y,p.z end,
    IsInvisible=function() return 0 end,HasLineOfSight=function() return 1 end,CanSee=function() return 1 end,
    CanMove=function() return 1 end
},{__index=unexpected})
local mod=dofile(base.."StepWatch.lua")
local function start()
    reset()
    return mod.Start(state,{linked=false,lead={5,1,0},goal={2,1,0},length=200},"hero","actor","field",{0,1,0},
        function(pos) return math.abs(pos[3])<0.7 end,function() return not fault.hazard end)
end
local function clock(x,dt)
    world.actor.x=x
    local fn=scheduled;scheduled=nil;now=now+(dt or 100)
    if fn then fn() end
end
for _,problem in ipairs({"battle","turn","selected","absent","dead","loading","region","users","linked","dialog",
    "switched","fall","npc","leader","paused","lost","mismatched","stale","overshoot","back","hazard","jump","invalid","lag","early"}) do
    local s=start()
    clock(.5);clock(.8)
    if problem=="dialog" then world.actor.ServerCharacter.InDialog=true
    elseif problem=="fall" then world.actor.Health.Hp=0
    elseif problem=="switched" then world.hero.ServerCharacter.LevelTransitionPending=true
    elseif problem=="npc" then world.hero=nil
    elseif problem=="leader" then world.hero.x=6
    elseif problem=="users" then fault.users=2
    elseif problem=="paused" then now=now-200
    elseif problem=="lost" then raw="";clock(.9);clock(1)
    elseif problem=="mismatched" then raw=raw:sub(1,-3)..":3"
    elseif problem=="stale" then epoch=epoch+4
    elseif problem=="overshoot" then world.actor.z=.75
    elseif problem=="back" then clock(.1)
    elseif problem=="jump" then clock(2)
    elseif problem=="invalid" then clock(0/0)
    elseif problem=="lag" then now=now+400
    elseif problem=="early" then s.closed=true
    else fault[problem]=true end
    clock(1.1)
    local fail=mod.Check(s,now,{1.1,1,0},true)
    assert(fail and not scheduled and bad==0,problem)
    local before=reads;clock(2);assert(before==reads)
end
local s=start()
local original=raw
clock(.3);raw="";clock(.7);clock(1.2);raw=original;clock(1.6);clock(2);clock(2)
local failure,result=mod.Check(s,now,{2,1,0},true)
assert(not failure and result.checks==6 and result.travel==200)
s.closed=true;local n=reads;clock(2);assert(n==reads and not scheduled)
s=start();clock(2);assert(mod.Check(s,now,{2,1,0},true)=="unproven")
s=start();clock(0);clock(0);clock(0);assert(mod.Check(s,now,{2,1,0},true)=="unproven")
s=start();clock(.2);clock(.6);clock(1.3);assert(mod.Check(s,now,{2,1,0},true)=="unproven")
s=start();clock(.2);clock(.6);clock(1.3);clock(1.15);clock(1.44);clock(1.18);clock(1.7)
assert(mod.Check(s,now,{1.7,1,0},true)=="offcourse")
s=start()
for i=1,301 do
    epoch=1760000000+math.floor(i/10)
    raw=epoch..raw:sub(11);clock(0)
end
assert(not scheduled and mod.Check(s,now,{0,1,0},false)=="unproven")
-- A simulated action has its own cancellable identity. Cancelling a stale
-- action must not target a different action, character or request.
local points={{0,1,0},{1,1,.25},{2,1,0}}
for _,case in ipairs({"cancel","end","lost","replaced","switched"}) do
    reset()
    local motor=driver()
    assert(not motor:begin(world,"hero","test",points,2))
    assert(not motor:begin(world,"actor","test",{{0,1,0},{3.02,1,0}},2))
    local h=assert(motor:begin(world,"actor","test",points,2))
    assert(not motor:begin(world,"actor","other",points,2))
    assert(not motor:cancel({}))
    motor:advance(world,"actor",h,true)
    local x=world.actor.x
    assert(x>0 and x<.21 and world.actor.z>0)
    if case=="cancel" then assert(motor:cancel(h))
    elseif case=="lost" then motor:advance(world,"actor",h,false)
    elseif case=="replaced" then world.actor={x=x}
    elseif case=="switched" then motor:advance(world,"hero",h,true) end
    for _=1,15 do motor:advance(world,"actor",h,true) end
    assert(world.hero.x==5 and not motor.active and not motor:cancel(h))
    if case=="end" then assert(world.actor.x==2 and world.actor.z==0 and motor.finished==1)
    else assert(world.actor.x==x and motor.stopped==1) end
    world.actor={x=0,y=1,z=0}
    assert(not motor:begin(world,"actor","test",points,2))
    local other=assert(motor:begin(world,"actor","new",points,2))
    assert(not motor:cancel(h) and motor:cancel(other))
end
print("PASS single step observation simulation")
