-- Optional pause detection. A short desktop lease is required before any
-- character access. Retain only one sample locally, never a path or a name.
local M={}
local sample
local function finite(n) return type(n)=="number" and n>=-1000000 and n<=1000000 end
local function observe(data,roster)
    if data.status~="ok" or data.fighting~=false or not data.session then return end
    local raw=Ext.IO.LoadFile("Campfire/read-roam.txt")
    if type(raw)~="string" or #raw>110 then return end
    local epoch,ticket,session,serial=raw:match("^(%d+):([a-f0-9]+):(%d+%-%d+):(%d+)$")
    if not epoch or #epoch>11 or #ticket~=32 or session~=data.session or #serial>10
        or tonumber(serial)~=data.serial then return end
    local utc=Ext.Timer.ClockEpoch()
    local age=utc-tonumber(epoch)
    if age<0 or age>5 or Osi.GetUserCount()~=1 or Osi.IsGameStateRunning()~=1 then return end
    for _,member in ipairs(data.party) do
        if member.phase~="free" or member.hp<=0 then return end
    end
    local id=tostring(Osi.GetHostCharacter()):sub(-36):lower()
    local owner=roster[id]
    if not owner or Osi.IsControlled(id)~=1 or Osi.CanMove(id)~=1 or Osi.IsOnStage(id)~=1
        or Osi.IsDead(id)~=0 or Osi.IsInCombat(id)~=0 or Osi.IsInForceTurnBasedMode(id)~=0 then return end
    local entity=Ext.Entity.Get(id)
    local ch=entity and entity.ServerCharacter
    if not ch or ch.InDialog~=false or ch.LevelTransitionPending~=false then return end
    local region=Osi.GetRegion(id)
    local x,y,z=Osi.GetPosition(id)
    if type(region)~="string" or region=="" or not finite(x) or not finite(y) or not finite(z) then return end
    local now=Ext.Timer.MonotonicTime()
    local a=sample
    local b={ticket=ticket,session=session,serial=serial,id=id,region=region,x=x,y=y,z=z,now=now,
        travel=0,moves=0,still=0}
    if not a or a.ticket~=ticket or a.id~=id or a.region~=region or a.session~=session or a.serial~=serial
        or now-a.now<500 or now-a.now>2300 then return b end
    local dx,dy,dz=x-a.x,y-a.y,z-a.z
    local dist=math.sqrt(dx*dx+dy*dy+dz*dz)
    -- Reject jumps, substantial changes of level and skipped frames.
    if math.abs(dy)>2 or dist>8 then return b end
    if a.offer and now-a.offer<35000 then b.offer=a.offer end
    if dist>=0.4 then
        b.travel=math.min(14,a.travel+dist)
        b.moves=math.min(4,a.moves+1)
    elseif dist<=0.12 then
        b.still=a.still+now-a.now
        if b.still<4000 then
            b.travel,b.moves=a.travel,a.moves
        elseif a.travel>=14 and a.moves>=4 and not b.offer then
            b.offer=now
        end
    end
    return b
end
function M.Reset() sample=nil end
function M.Poll(data,roster)
    local ok,nextSample=pcall(observe,data,roster)
    sample=ok and nextSample or nil
    if sample then
        -- The desktop gets a lease acknowledgement and one expiring event id.
        data.roamAck=sample.ticket
        if sample.offer then data.rest=tostring(math.floor(sample.offer)) end
    end
end
return M
