-- Opt-in build only. No game commands. One direction at a time, expressed
-- relative to the current position. All path and surface data stay here.
local M={}
local net=Ext.ServerNet or Ext.Net
local function gap(a,b)
    return math.sqrt((a[1]-b[1])^2+(a[2]-b[2])^2+(a[3]-b[3])^2)
end
local function same(a,b)
    return a and tostring(a):sub(-36):lower()==b
end
-- Being unlinked from the host alone does not mean the traveler is alone.
-- Reconfirm both avatars and reject another party member following the actor.
local function isolated(leader,actor)
    local avatars=Osi.DB_Avatars:Get(nil)
    local party=Osi.DB_PartyMembers:Get(nil)
    if not avatars or #avatars<2 or #avatars>64 or not party or #party<2 or #party>32 then return false end
    local host,traveler,member,companion=false,false,false,false
    for _,row in ipairs(avatars) do
        host=host or same(row[1],leader)
        traveler=traveler or same(row[1],actor)
    end
    for _,row in ipairs(party) do
        if same(row[1],actor) then companion=true
        else
            if not row[1] or Osi.InSamePartyGroup(actor,row[1])~=0 then return false end
            member=member or same(row[1],leader)
        end
    end
    return host and traveler and member and companion and party
end
local function identity(leader,actor,number)
    local who=Osi.GetReservedUserID(actor)
    local e=Ext.Entity.Get(actor)
    return type(who)=="number" and who~=-65536 and Osi.GetReservedUserID(leader)==who
        and same(Osi.GetHostCharacter(),leader) and same(Osi.GetCurrentCharacter(who),actor)
        and Osi.IsControlled(actor)==1 and Osi.IsControlled(leader)==0 and Osi.GetUserCount()==1
        and Osi.IsPlayer(actor)==1 and Osi.IsPartyMember(actor)==1
        and Osi.IsPartyFollower(actor)==0 and Osi.IsSummon(actor)==0 and Osi.IsInPartyWith(leader,actor)==1
        and Osi.CanMove(actor)==1 and Osi.InSamePartyGroup(actor,leader)==0
        and Osi.IsInvisible(leader)==0 and Osi.IsInvisible(actor)==0
        and Osi.CanSee(actor,leader)==1 and Osi.CanSee(leader,actor)==1
        and Osi.HasLineOfSight(actor,leader)==1 and Osi.HasLineOfSight(leader,actor)==1
        and e and e:GetNetId()==number and isolated(leader,actor)
end
-- The tile occupied by the walker cannot be treated as a blocker. Check
-- other visible people explicitly, including unlinked party members who
-- are intentionally absent from the traveler's summary.
local function occupied(actor,pos,x,z,grade,span,party,view)
    local function near(id)
        local a,h,b=Osi.GetPosition(id)
        if type(a)~="number" or type(h)~="number" or type(b)~="number"
            or not (math.abs(a)<=100000 and math.abs(h)<=100000 and math.abs(b)<=100000) then return true end
        local dx,dz=a-pos[1],b-pos[3]
        local t=math.max(0,math.min(span,dx*x+dz*z))
        return math.abs(h-pos[2]-grade*t)<=1 and (dx-x*t)^2+(dz-z*t)^2<=0.68^2
    end
    for id,band in pairs(view.bands) do
        if band=="close" and near(id) then return true end
    end
    for _,row in ipairs(party) do
        local id=row[1]
        if not same(id,actor) and Osi.IsOnStage(id)==1 and Osi.IsInvisible(id)==0
            and Osi.CanSee(actor,id)==1 and Osi.HasLineOfSight(actor,id)==1 and near(id) then return true end
    end
    return false
end
local function corridor(pos,x,z,grade,span,clear)
    -- Sample the centre and both sides of the next short piece, including
    -- braking room at a final point. A corner is never a straight shortcut.
    local count=math.ceil(span/0.16)
    for i=1,count do
        local d=span*i/count
        for side=-1,1 do
            local offset=0.23*side
            if not clear({pos[1]+d*x-offset*z,pos[2]+grade*d,pos[3]+d*z+offset*x},d>0.68) then return end
        end
    end
    return true
end
function M.New(m,p,leader,actor,clear,glance)
    if not m.pilot or not p.view or p.linked or actor==leader or m.mode~="j"
        or not net or not net.IsHost() or Osi.GetUserCount()~=1 then return end
    local number=Ext.Entity.Get(actor):GetNetId()
    if type(number)~="number" or number<=0 or number>4294967295 or math.floor(number)~=number
        or not identity(leader,actor,number) then return end
    local motor={landed=false}
    local points=p.points
    local corner=2
    local last,started,progress,sample,previous,closed
    local first=Ext.Timer.MonotonicTime()
    local function send(kind,x,z,speed)
        if not net.IsHost() or Osi.GetUserCount()~=1 then return false end
        -- A dry check carries no direction, even inside the local host.
        if m.probe then
            if kind=="P" then kind="K" elseif kind=="D" or kind=="Z" then kind="V" end
            x,z,speed=0,0,0
        end
        net.PostMessageToClient(actor,"Campfire.Walk.1",Ext.Json.Stringify({
            run=m.run,session=m.session,serial=m.serial,stamp=Ext.Timer.MonotonicTime(),
            seat=number,kind=kind,x=x,z=z,speed=speed
        }))
        return true
    end
    function motor.Close(reason)
        if closed then return end
        closed=true
        local codes={blocked="B",danger="H",changed="V"}
        if not motor.landed then send(codes[reason] or "X",0,0,0) end
    end
    function motor.Tick(pos,t)
        if closed or t<first or t-first>17500 or last and (t<=last or t-last>140) then return "unproven" end
        last=t
        local party=identity(leader,actor,number)
        if not party then return "changed" end
        if motor.landed then
            if gap(pos,sample)>0.24 or gap(pos,p.goal)>0.42 then return "offcourse" end
            return
        end
        if not started and t-first>12500 then return "stalled" end
        if not started and gap(pos,p.origin)>0.045 then
            if m.probe then return "changed" end
            started,progress,sample=t,t,pos
        end
        if started then
            if t-started>4200 or t-progress>550 then return "stalled" end
            if gap(pos,sample)>0.055 then sample,progress=pos,t end
        end
        if previous and gap(pos,previous)>0.38 then return "unproven" end
        previous=pos
        local view=glance(true)
        if not view or not view.bands then return "uncertain" end
        if view.alert then return "danger" end
        while corner<#points and gap(pos,points[corner])<=0.125 do corner=corner+1 end
        local a,b=points[corner-1],points[corner]
        local vx,vz=b[1]-a[1],b[3]-a[3]
        local len2=vx*vx+vz*vz
        if len2<0.0001 then return "blocked" end
        local ratio=((pos[1]-a[1])*vx+(pos[3]-a[3])*vz)/len2
        if ratio< -0.17/math.sqrt(len2) or ratio>1+0.14/math.sqrt(len2)
            or math.abs((pos[1]-a[1])*vz-(pos[3]-a[3])*vx)/math.sqrt(len2)>0.19 then return "offcourse" end
        if corner==#points and gap(pos,p.goal)<=0.23 then
            if not started or not clear(pos,false) then return "unproven" end
            if not send("Z",0,0,0) then return "unavailable" end
            motor.landed=true;sample=pos
            return
        end
        local x,z=b[1]-pos[1],b[3]-pos[3]
        local d=math.sqrt(x*x+z*z)
        if d<0.04 or math.abs(b[2]-pos[2])>d*0.36+0.06 then return "blocked" end
        x,z=x/d,z/d
        local span=math.min(d+(corner==#points and 0.20 or 0),0.85)
        local grade=(b[2]-pos[2])/d
        if not clear(pos,false) or not corridor(pos,x,z,grade,span,clear)
            or occupied(actor,pos,x,z,grade,span,party,view) then return "blocked" end
        if not clear(p.goal,gap(pos,p.goal)>0.68) then return "blocked" end
        local speed=d<0.52 and 350 or d<0.92 and 395 or 450
        if not send(started and "D" or "P",x,z,speed) then return "unavailable" end
    end
    return motor
end
return M
