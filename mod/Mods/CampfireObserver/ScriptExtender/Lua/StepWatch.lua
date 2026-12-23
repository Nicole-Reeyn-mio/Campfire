-- Extra read-only checks between two desktop heartbeats. A trace is local to
-- one confirmed route. Keep one point and totals, never a path history.
local M={}
local function bounded(n) return type(n)=="number" and n>=-100000 and n<=100000 end
local function gap(a,b)
    return math.sqrt((a[1]-b[1])^2+(a[2]-b[2])^2+(a[3]-b[3])^2)
end
local function free(id,region)
    local e=Ext.Entity.Get(id)
    local ch=e and e.ServerCharacter
    return ch and ch.InDialog==false and ch.LevelTransitionPending==false and e.Health and e.Health.Hp>0
        and Osi.GetRegion(id)==region and Osi.IsOnStage(id)==1 and Osi.IsDead(id)==0
        and Osi.IsInCombat(id)==0 and Osi.IsInForceTurnBasedMode(id)==0
end
local function location(id)
    local x,y,z=Osi.GetPosition(id)
    if not bounded(x) or not bounded(y) or not bounded(z) then error("position") end
    return {x,y,z}
end
local function permitted(s,now)
    local raw=Ext.IO.LoadFile("Campfire/read-sight.txt")
    -- The desktop removes the previous marker just before writing the next.
    if not raw or raw=="" then return now-s.seen<=260 end
    if type(raw)~="string" or #raw>224 then return false end
    local epoch,ticket,rest=raw:match("^(%d+):([0-9a-f]+):(.+)$")
    if not epoch or #epoch>11 or #ticket~=32 or rest~=s.suffix then return false end
    local age=Ext.Timer.ClockEpoch()-tonumber(epoch)
    if age<0 or age>3 then return false end
    s.seen=now
    return true
end
local function valid(s,t)
    return t>=s.last and t-s.last<=320 and t-s.start<=30000 and s.count<384
end
local function sample(s)
    local t=Ext.Timer.MonotonicTime()
    if not valid(s,t) or not permitted(s,t) then return "unproven" end
    if Osi.GetUserCount()~=1 or Osi.IsGameStateRunning()~=1 or Osi.IsControlled(s.actor)~=1
        or Osi.InSamePartyGroup(s.leader,s.actor)~=s.linked
        or not free(s.actor,s.region) or not free(s.leader,s.region)
        or gap(location(s.leader),s.anchor)>0.45 then return "changed" end
    local pos=location(s.actor)
    local segment=gap(pos,s.point)
    local current=gap(pos,s.origin)
    local remaining=gap(pos,s.goal)
    -- A jump straight to the endpoint is not evidence of walking.
    if segment>math.min(1.12,0.18+(t-s.last)*0.010) then return "unproven" end
    if current>3 or remaining>s.closest+0.42 or not s.inside(pos) then return "offcourse" end
    if segment>0.01 and not s.ground(pos) then return "blocked" end
    s.total=s.total+segment
    if s.total>s.limit+0.5 then return "offcourse" end
    if current>0.14 and remaining>0.14 then s.middle=true end
    s.closest=math.min(s.closest,remaining)
    s.last,s.point,s.count=t,pos,s.count+1
    if s.motor then return s.motor.Tick(pos,t) end
end
local function tick(s)
    if s.closed or s.problem then return end
    local ok,reason=pcall(sample,s)
    if not ok or reason then s.problem=ok and reason or "unproven"
    elseif not pcall(Ext.Timer.WaitForRealtime,s.motor and 50 or 100,function() tick(s) end) then
        s.problem="unproven"
    end
    if s.problem and s.motor then pcall(s.motor.Close,s.problem) end
end
function M.Start(m,p,main,actor,region,origin,inside,ground,motor)
    local t=Ext.Timer.MonotonicTime()
    local s={last=t,start=t,seen=t,count=0,total=0,actor=actor,leader=main,region=region,
        linked=p.linked and 1 or 0,origin=origin,anchor=p.lead,point=origin,goal=p.goal,
        closest=gap(origin,p.goal),limit=p.length/100,inside=inside,ground=ground,
        motor=motor,suffix=table.concat({m.session,m.serial,m.scope,m.mode,m.main,m.other,m.run,motor and (m.probe and "4" or "3") or "2"},":")}
    Ext.Timer.WaitForRealtime(motor and 50 or 100,function() tick(s) end)
    return s
end
function M.Check(s,t,pos,arrived)
    if s.problem then return s.problem end
    if s.closed or not valid(s,t) then return "unproven" end
    if s.motor and s.motor.landed and gap(s.point,pos)>0.24 then return "unproven" end
    if arrived then
        if s.count<3 or not s.middle or gap(s.point,pos)>0.12 then return "unproven" end
        return nil,{checks=s.count,travel=math.floor(s.total*100+0.5)}
    end
end
return M
