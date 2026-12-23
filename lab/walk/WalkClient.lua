-- Local host only. Convert a short-lived world-space direction to two SDL
-- axes. Nothing here sends input. A separate laboratory plugin must also see
-- a live desktop lease and an explicit press in the foreground game.
local net=Ext.ClientNet or Ext.Net
local file="Campfire/stride.txt"
local current,seen,retired
local function bounded(n,min,max)
    return type(n)=="number" and n>=min and n<=max
end
local function integer(n,min,max)
    return bounded(n,min,max) and n==math.floor(n)
end
local function sameRun(a,b)
    return a.run==b.run and a.seat==b.seat and a.session==b.session and a.serial==b.serial
end
local function permitted(msg,now)
    local raw=Ext.IO.LoadFile("Campfire/read-sight.txt")
    if not raw or raw=="" then
        return current and sameRun(current,msg) and seen and now>=seen and now-seen<=200
    end
    if type(raw)~="string" or #raw>224 then return end
    local stamp,ticket,session,serial,scope,a,b,run,mode=raw:match(
        "^(%d+):([a-f0-9]+):(%d+%-%d+):(%d+):([a-f0-9]+):j:([a-f0-9]+):([a-f0-9]+):([a-f0-9]+):([34])$")
    if not stamp or (mode=="4")~=(msg.kind=="K") or #stamp>11 or #ticket~=32 or #scope~=32 or #a~=24 or #b~=24 or a==b
        or run~=msg.run or session~=msg.session or tonumber(serial)~=msg.serial then return end
    local age=Ext.Timer.ClockEpoch()-tonumber(stamp)
    if age<0 or age>2 then return end
    seen=now
    return true
end
local function emit(run,t,kind,x,y)
    local line=string.format("CW1 %s %.0f %s %d %d!",run,t,kind,x,y)
    if Ext.IO.SaveFile(file,line)==false then error("no sample") end
end
local function close(kind)
    local m=current
    current,seen=nil,nil
    if m then
        retired=m.run
        pcall(emit,m.run,Ext.Timer.MonotonicTime(),kind or "X",0,0)
    end
end
local function unit(x,z)
    if not bounded(x,-1.01,1.01) or not bounded(z,-1.01,1.01) then return end
    local len=math.sqrt(x*x+z*z)
    if len>=0.18 and len<=1.01 then return x/len,z/len end
end
local function project(m)
    local active
    for _,camera in ipairs(Ext.Entity.GetAllEntitiesWithComponent("Camera")) do
        local c=camera.Camera
        if c and c.Active then
            if active then return end
            active=camera
        end
    end
    local cam=active and active.Camera
    local game=active and active.GameCameraBehavior
    if not cam or cam.AcceptsInput~=true or cam.UseSplitScreenFov~=false or not game
        or game.IsPaused~=false or game.IsRotating~=false or game.IsSnapping~=false
        or game.SelectMode~=false or game.TacticalMode or game.TargetFalling then return end
    local target=game.FollowTarget or game.Target
    if not target or target:GetNetId()~=m.seat then return end
    local ch=target.ClientCharacter
    local control=ch and ch.InputController
    if not ch or ch.Active~=true or ch.IsPlayer~=true or ch.InDialog~=false or ch.Climbing~=false
        or ch.Airborne~=false or ch.RemovingFromLevel~=false or not control or control.Active~=true
        or control.IsInSelectorMode_M~=false or control.IsMouseHold~=false
        or control.IsMouseHoldMoving~=false or control.IsMousePressed~=false then return end
    local task=control.RunningTask
    if task and task.TaskType~="MoveController" and task.TaskType~=2 and tostring(task.TaskType)~="MoveController" then return end
    -- Right and screen-up projected onto XZ. Reject tilted, near-horizontal
    -- or non-orthogonal camera bases instead of guessing a compass bearing.
    local inv=cam.Controller.Camera.InvViewMatrix
    local rx,rz=unit(inv[1],inv[3])
    local fx,fz=unit(inv[5],inv[7])
    if not rx or not fx or inv[1]^2+inv[3]^2<0.98 or math.abs(rx*fx+rz*fz)>0.045 then return end
    -- Keep the original basis for the entire step. Several small camera
    -- shifts must not add up to a silent reversal of the intended direction.
    if current then
        if rx*current.rx+rz*current.rz<0.996 or fx*current.fx+fz*current.fz<0.996 then return end
        m.rx,m.rz,m.fx,m.fz=current.rx,current.rz,current.fx,current.fz
    else
        m.rx,m.rz,m.fx,m.fz=rx,rz,fx,fz
    end
    if m.kind=="K" then return 0,0 end
    local x=(m.x*rx+m.z*rz)*m.speed
    local y=-(m.x*fx+m.z*fz)*m.speed
    return math.floor(x+0.5),math.floor(y+0.5)
end
local function receive(raw)
    if type(raw)~="string" or #raw>420 or not net.IsHost() then return close() end
    local state=Ext.Utils.GetGameState()
    if state~="Running" and state~=18 then return close() end
    local m=Ext.Json.Parse(raw)
    local now=Ext.Timer.MonotonicTime()
    if type(m)~="table" or type(m.run)~="string" or #m.run~=32 or not m.run:match("^[a-f0-9]+$")
        or type(m.session)~="string" or #m.session>42 or not m.session:match("^%d+%-%d+$")
        or not integer(m.serial,0,2147483647) or not integer(m.seat,1,4294967295)
        or not integer(m.stamp,1,999999999999999) or m.stamp>now or now-m.stamp>100 then return close() end
    if m.run==retired then return end
    if current and not sameRun(current,m) then close() end
    if m.kind=="Z" or m.kind=="X" or m.kind=="B" or m.kind=="V" or m.kind=="H" then
        if current then close(m.kind) end
        return
    end
    local check=m.kind=="K"
    if current and ((current.kind=="K")~=check or m.stamp<=current.stamp or m.stamp-current.stamp>150)
        or not permitted(m,now) then return close() end
    if check then
        if m.x~=0 or m.z~=0 or m.speed~=0 then return close() end
    elseif (m.kind~="D" and m.kind~="P") or not bounded(m.x,-1,1) or not bounded(m.z,-1,1)
        or math.abs(m.x*m.x+m.z*m.z-1)>0.002 or (m.speed~=350 and m.speed~=395 and m.speed~=450) then return close() end
    local x,y=project(m)
    if not x then current=m;return close("C") end
    current=m
    emit(m.run,m.stamp,m.kind,x,y)
end
Ext.Events.NetMessage:Subscribe(function(evt)
    if evt.Channel=="Campfire.Walk.1" and not pcall(receive,evt.Payload) then close() end
end)
Ext.Events.SessionLoading:Subscribe(function() close() end)
Ext.Events.SessionLoaded:Subscribe(function() close() end)
return true
