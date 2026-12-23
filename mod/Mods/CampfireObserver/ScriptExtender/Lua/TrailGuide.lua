-- Single-player local directions. A path query is never a movement request.
-- The desktop chooses one of two intents; all destinations originate here.
local M, plan, offer, landing = {}, nil, nil, nil
local level = Ext.Level
local net = Ext.ServerNet or Ext.Net
M.Ready = level and type(level.BeginPathfindingImmediate)=="function"
    and type(level.FindPath)=="function" and type(level.ReleasePath)=="function"
    and type(level.GetTileDebugInfo)=="function" and type(level.GetHeightsAt)=="function"
M.Hints = M.Ready and net and type(net.PostMessageToClient)=="function" and type(net.IsHost)=="function"
M.Decisions=M.Ready
local hasStep,step=pcall(function() return Ext.Require("StepWatch.lua") end)
M.Step=M.Ready and hasStep and type(step)=="table" and type(step.Start)=="function" and type(step.Check)=="function"
    and type(Ext.Timer.WaitForRealtime)=="function"
local channel="Campfire.Guide.1"
local function finite(x) return type(x)=="number" and x>=-100000 and x<=100000 end
local function vec(v)
    if not v or not finite(v[1]) or not finite(v[2]) or not finite(v[3]) then error("missing vector") end
    return {v[1],v[2],v[3]}
end
local function distance(a,b)
    return math.sqrt((a[1]-b[1])^2+(a[2]-b[2])^2+(a[3]-b[3])^2)
end
local function segment(a,b,k)
    return {a[1]+(b[1]-a[1])*k, a[2]+(b[2]-a[2])*k, a[3]+(b[3]-a[3])*k}
end
local function cm(n) return math.floor(n*100+0.5) end
local function cleanSurface(value)
    return value=="None" or value==0 or tostring(value)=="None" or type(value)=="table" and value.Label=="None"
end
local function floorAt(point,tolerance)
    local heights=level.GetHeightsAt(point[1],point[3])
    if not heights or #heights>32 then return end
    local best=nil
    for _,h in ipairs(heights) do
        if not finite(h) then return end
        if math.abs(h-point[2])<=tolerance then
            if best and math.abs(best-h)>0.15 then return end
            if not best or math.abs(h-point[2])<math.abs(best-point[2]) then best=h end
        end
    end
    return best
end
-- GetTileDebugInfo reuses a single object. Check it immediately. Never
-- identify or describe a hidden obstacle to the player, even on rejection.
local function suitable(point,stand,knownFloor)
    -- v33 can return the last tile when a coordinate misses the grid.
    if not knownFloor and not floorAt(point,0.32) then return false end
    local tile=level.GetTileDebugInfo(point)
    if not tile or not cleanSurface(tile.GroundSurface) or not cleanSurface(tile.CloudSurface) then return false end
    local f,e=tile.Flags,tile.ExtraFlags
    if not f or not e or f.WalkBlock~=false or e.Chasm~=false then return false end
    if f.WalkBlock2 or f.WalkBlockItem or f.Blocker or f.SlopeBlock or f.Door or f.Trap
        or f.StaticBlock or f.GenericBlock or f.PaintedBlock
        or f.DoorItemBlock or f.Portal or f.PortalTarget or e.Ledge or e.SubgridEdge then return false end
    return not stand or f.WalkBlockCharacter==false
end
local function endpoint(origin,dx,dz,step)
    local target={origin[1]+step*dx,origin[2],origin[3]+step*dz}
    target[2]=floorAt(target,0.45)
    if target[2] and suitable(target,true,true) then return target end
end
local function checkPath(path,origin,goal)
    -- Options belong to this disposable query, never the character.
    path.CanUsePortals=false
    path.CanUseCombatPortals=false
    path.CanUseLadders=false
    path.WorldClimbType=0
    path.WorldDropType=0
    path.CloseEnoughMin=0
    path.CloseEnoughMax=0
    if path.UsePlayerWeighting then path:UsePlayerWeighting(true,true) end
    if level.FindPath(path)~=true or path.SearchComplete~=true or path.GoalFound~=true then return end
    if path.Climbing~=false or path.HasLimitNode~=false or not path.AoOPositions or #path.AoOPositions~=0
        or distance(vec(path.SourceOriginal),origin)>0.25 then return end
    local nodes=path.Nodes
    if not nodes or #nodes<1 or #nodes>24 then return end
    local points={origin}
    local inverted=distance(vec(nodes[1].Position),goal)<distance(vec(nodes[#nodes].Position),goal)
    for n=1,#nodes do
        local node=nodes[inverted and (#nodes+1-n) or n]
        if node.Portal and node.Portal:IsAlive() then return end
        local p=vec(node.Position)
        if math.abs(p[2]-origin[2])>0.55 then return end
        if distance(points[#points],p)>0.01 then points[#points+1]=p end
    end
    if #points<2 or distance(points[#points],goal)>0.32 then return end
    -- Sum actual segments, not just a straight-line endpoint or a reported
    -- cost. Never turn a partial path into an invented final segment.
    local total,probes=0,{}
    for i=2,#points do
        local a,b=points[i-1],points[i]
        local span=distance(a,b)
        total=total+span
        if total>3.0 or math.abs(a[2]-b[2])>0.46 then return end
        local count=math.ceil(span/0.35)
        for j=1,count do
            local point=segment(a,b,j/count)
            if not suitable(point,i==#points and j==count) then return end
            probes[#probes+1]=point
        end
    end
    local finish=points[#points]
    local reach=distance(origin,finish)
    if reach<1 or reach>2.35 or total>reach+0.75 then return end
    return {origin=origin,goal=finish,reach=cm(reach),length=cm(total),points=points,probes=probes}
end
local function find(actor,origin,goal)
    local entity=Ext.Entity.Get(actor)
    if not entity or not entity.ServerCharacter or not entity.Transform then return nil,"unavailable" end
    local path=level.BeginPathfindingImmediate(entity,goal)
    if not path then return nil,"unavailable" end
    local ok,result=pcall(checkPath,path,origin,goal)
    local freed=pcall(level.ReleasePath,path)
    if not ok or not freed then return nil,"unavailable" end
    return result
end
-- Stay in the requested half-plane. Prefer both straight destinations over
-- turning. A blocked landing must not silently reverse an approach/departure.
-- This is a bounded fan of engine queries, not a fabricated detour segment.
local attempts={{2,0},{1.25,0},{1.85,32},{1.85,-32},{1.65,48},{1.65,-48}}
local function choose(actor,lead,origin,toward)
    local dx,dz=lead[1]-origin[1],lead[3]-origin[3]
    local gap=math.sqrt(dx^2+dz^2)
    if gap<0.8 or gap>12 or math.abs(origin[2]-lead[2])>1.2 then return nil,"range" end
    if toward and gap<=3 then return nil,"near" end
    local scale=(toward and 1 or -1)/gap
    local before=distance(origin,lead)
    for _,try in ipairs(attempts) do
        local angle=math.rad(try[2])
        local x=scale*(dx*math.cos(angle)-dz*math.sin(angle))
        local z=scale*(dz*math.cos(angle)+dx*math.sin(angle))
        local target=endpoint(origin,x,z,try[1])
        if target then
            local result,err=find(actor,origin,target)
            if err then return nil,err end
            if result then
                local progress=(before-distance(result.goal,lead))*(toward and 1 or -1)
                if progress>=0.5 then
                    if try[2]~=0 then result.bend=try[2] end
                    return result
                end
            end
        end
    end
    return nil,"blocked"
end

-- Compare both polylines at every corner of either path, using distance
-- traveled as the parameter. Equal endpoints and cost alone do not tell
-- which side of an obstacle a path uses. Extra collinear nodes are fine.
local function agrees(a,b,tolerance)
    local function lengths(path)
        local d={0}
        for i=2,#path do d[i]=d[i-1]+distance(path[i-1],path[i]) end
        return d
    end
    local function follows(p,q,dp,dq)
        local j=2
        for i,point in ipairs(p) do
            local d=dp[i]/dp[#dp]*dq[#dq]
            while j<#q and dq[j]<d do j=j+1 end
            local k=(d-dq[j-1])/(dq[j]-dq[j-1])
            if distance(point,segment(q[j-1],q[j],k))>tolerance then return false end
        end
        return true
    end
    local da,db=lengths(a.points),lengths(b.points)
    return follows(a.points,b.points,da,db) and follows(b.points,a.points,db,da)
end

local function onRoute(p,point)
    for i=2,#p.points do
        local a,b=p.points[i-1],p.points[i]
        local dot=0
        for k=1,3 do dot=dot+(point[k]-a[k])*(b[k]-a[k]) end
        local t=math.max(0,math.min(1,dot/(distance(a,b)^2)))
        if distance(point,segment(a,b,t))<=0.7 then return true end
    end
    return false
end

function M.Reset()
    if plan and plan.trace then
        plan.trace.closed=true
        if plan.trace.motor then pcall(plan.trace.motor.Close) end
    end
    plan,offer,landing=nil,nil,nil
end
function M.Expire(data)
    if not plan and not offer and not landing then return end
    local t=Ext.Timer.MonotonicTime()
    local snapshot=landing or offer
    if snapshot then
        if not data or data.status~="ok" or data.fighting~=false or data.session~=snapshot.session
            or data.serial~=snapshot.serial or t<snapshot.at or t-snapshot.at>(landing and 8000 or 60000) then M.Reset() end
        return
    end
    if not data or data.status~="ok" or data.fighting~=false or data.session~=plan.session or data.serial~=plan.serial
        or t<plan.last or (not plan.started and t-plan.last>20000)
        or (plan.started and (t-plan.last>2600 or t-plan.started>30000)) then M.Reset() end
end
local function stop(phase)
    M.Reset()
    return {phase=phase}
end
local function summary(p,phase,remaining,delta)
    return {phase=phase,toward=p.toward,linked=p.linked,reach=p.reach,length=p.length,left=cm(remaining),moved=cm(delta),bend=p.bend}
end
-- A pointer hint is optional and restricted to the local host's selected
-- character. The game client receives a short-lived position in RAM only.
local function hint(p,m,other,left)
    if (m.mode~="h" and m.mode~="q") or not M.Hints or not net.IsHost() or Osi.GetUserCount()~=1
        or Osi.IsControlled(other.id)~=1 then return end
    net.PostMessageToClient(other.id,channel,Ext.Json.Stringify({
        version=1,run=m.run,session=m.session,serial=m.serial,stamp=Ext.Timer.ClockEpoch(),slot=other.seat.slot,
        goal=p.goal,toward=p.toward,left=cm(left)
    }))
end
local function visible(a,b)
    return Osi.IsInvisible(a)==0 and Osi.IsInvisible(b)==0 and Osi.HasLineOfSight(a,b)==1
        and Osi.HasLineOfSight(b,a)==1 and Osi.CanSee(a,b)==1 and Osi.CanSee(b,a)==1
end
local function snapshot(glance,deciding)
    local ok,view=pcall(glance,deciding)
    if ok and view then return view end
end
local function changes(before,glance)
    if before then
        local after=snapshot(glance)
        if after then
            local added=0
            for id in pairs(after.ids) do if not before.ids[id] then added=added+1 end end
            return {before=before.count,after=after.count,added=added}
        end
    end
    return {partial=true}
end
-- The game, never the language model, supplies the available directions.
-- UUIDs and exact positions stay on the server. The desktop receives only
-- range bands, counts and two booleans. A refresh never renews an offer.
local function inspect(glance)
    local view=snapshot(glance,true)
    if not view or not view.bands then return nil,"uncertain" end
    if view.alert then return nil,"danger" end
    return view
end
local function sameSight(first,now)
    if first.count~=now.count then return false end
    for id,band in pairs(first.bands) do if now.bands[id]~=band then return false end end
    return true
end
local function assess(m,key,pair,actor,lead,origin,glance,t)
    local initial=m.mode=="s" or m.mode=="f"
    local prior
    if m.mode=="f" then
        -- One handoff from a verified stop. A new run alone cannot turn an
        -- unrelated place, person or reload into a continuation of the trip.
        if not landing or landing.pair~=pair or landing.run==m.run or t<landing.at or t-landing.at>8000 then
            return stop("expired")
        end
        prior=landing
    elseif not initial then
        if not offer or offer.key~=key or t<offer.at or t-offer.at>60000 then return stop("expired") end
        prior=offer
    end
    local selected=Osi.IsControlled(actor)
    if selected~=0 and selected~=1 then return stop("unavailable") end
    if prior and (selected~=prior.selected or distance(prior.lead,lead)>0.15 or distance(prior.origin,origin)>0.15) then
        return stop("changed")
    end
    if initial then M.Reset() end
    local view,reason=inspect(glance)
    if not view then return stop(reason) end
    if prior and not sameSight(prior.view,view) then return stop("changed") end
    local gap=distance(lead,origin)
    if gap>12 then return stop("range") end
    local band=gap<=3 and 1 or gap<=8 and 2 or 3
    if not initial and band~=offer.band then return stop("changed") end
    if initial then
        local approach,err=choose(actor,lead,origin,true)
        if err=="unavailable" or err=="range" then return stop(err) end
        local depart
        if gap<=9.5 then
            depart,err=choose(actor,lead,origin,false)
            if err=="unavailable" then return stop(err) end
        end
        if not approach and not depart then return stop("blocked") end
        offer={key=key,session=m.session,serial=m.serial,at=t,view=view,origin=origin,lead=lead,band=band,
            approach=approach,depart=depart,selected=selected}
    else
        for _,name in ipairs({"approach","depart"}) do
            local candidate=offer[name]
            if candidate then
                for i,point in ipairs(candidate.probes) do
                    if not suitable(point,i==#candidate.probes) then return stop("blocked") end
                end
            end
        end
    end
    if initial or m.mode=="i" then
        return {phase="options",band=band,close=view.close,mid=view.mid,far=view.far,
            approach=offer.approach~=nil,depart=offer.depart~=nil}
    end
    local toward=m.mode=="x"
    local candidate=offer[toward and "approach" or "depart"]
    if not candidate then return stop("blocked") end
    local fresh,err=choose(actor,lead,origin,toward)
    if not fresh then return stop(err) end
    if candidate.bend~=fresh.bend or distance(candidate.goal,fresh.goal)>0.2
        or math.abs(candidate.length-fresh.length)>30 or not agrees(candidate,fresh,0.2) then return stop("changed") end
    fresh.view=offer.view
    return nil,fresh
end
function M.Poll(m,main,other,lead,origin,region,glance)
    local t=Ext.Timer.MonotonicTime()
    local pair=table.concat({m.session,m.serial,m.scope,main.id,other.id,main.seat.slot,other.seat.slot,
        tostring(other.seat.avatar),region},":")
    local key=m.run..":"..pair
    local observe=m.mode=="j" or m.mode=="q"
    local comparing=m.mode=="p" or m.mode=="h" or observe
    if comparing and (not plan or plan.key~=key) then return stop("expired") end
    local linked=Osi.InSamePartyGroup(main.id,other.id)
    if linked~=0 and linked~=1 then return stop("unavailable") end
    if not visible(main.id,other.id) then return stop("hidden") end
    if Osi.CanMove(other.id)~=1 then return stop("blocked") end
    lead,origin=vec(lead),vec(origin)
    if not comparing then
        local decision=m.mode:match("^[sfixy]$")~=nil
        local toward=m.mode=="a" or m.mode=="c" or m.mode=="x"
        local path,err
        if decision then
            if not other.seat.avatar then return stop("changed") end
            if linked~=0 then return stop("linked") end
            local reply
            reply,path=assess(m,key,pair,other.id,lead,origin,glance,t)
            if reply then return reply end
            M.Reset()
        else
            M.Reset()
            path,err=choose(other.id,lead,origin,toward)
            if not path then return stop(err) end
        end
        plan=path
        plan.key,plan.serial,plan.session=key,m.serial,m.session
        plan.lead,plan.linked,plan.toward,plan.last=lead,linked==1,toward,t
        return summary(plan,"proposed",distance(origin,plan.goal),0)
    end
    local p=plan
    if p.armed~=nil and (p.armed~=(m.pilot==true) or p.probe~=(m.probe==true)) then return stop("expired") end
    p.armed,p.probe=m.pilot==true,m.probe==true
    if p.armed and (not M.Pilot or not m.step or not p.view or not other.seat.avatar
        or linked~=0 or m.mode~="j") then return stop("changed") end
    if p.step~=nil and p.step~=(m.step==true) then return stop("expired") end
    p.step=m.step==true
    if p.step and not M.Step then return stop("unavailable") end
    if p.trace then
        local reason=step.Check(p.trace,t,origin,false)
        if reason then return stop(reason) end
    end
    if (linked==1)~=p.linked or distance(lead,p.lead)>0.45 then return stop("changed") end
    if p.mode and p.mode~=m.mode then return stop("expired") end
    local liveGlance=glance
    if p.view then
        if not observe then return stop("expired") end
        local current,reason=inspect(glance)
        if not current then return stop(reason) end
        if not p.checked and not sameSight(p.view,current) then return stop("changed") end
        p.latest=current
        glance=function() return current end
    end
    p.started=p.started or t
    p.mode,p.last=m.mode,t
    local left,delta=distance(p.goal,origin),distance(origin,p.origin)
    if not p.checked and delta>0.15 then return stop("changed") end
    if Osi.IsControlled(other.id)~=1 then
        if p.checked then return stop("changed") end
        return summary(p,"pick",left,delta)
    end
    if not p.checked then
        local verified,err=find(other.id,origin,p.goal)
        if err then return stop(err) end
        if not verified or distance(verified.goal,p.goal)>0.2 or math.abs(verified.length-p.length)>30 then return stop("blocked") end
        if p.armed and (delta>0.04 or not agrees(p,verified,0.12)) then return stop("changed") end
        p.checked=true
        p.points,p.probes=verified.points,verified.probes
        if observe then p.first=snapshot(glance) end
        if p.step then
            local motor
            if p.armed then
                motor=M.Pilot.New(m,p,main.id,other.id,suitable,liveGlance)
                if not motor then return stop("unavailable") end
            end
            p.trace=step.Start(m,p,main.id,other.id,region,origin,
                function(point) return onRoute(p,point) end,function(point) return suitable(point,false) end,motor)
        end
    else
        -- A door or surface can change after the initial check. Retest the
        -- short path, including intermediate ground, before giving a hint.
        for i,point in ipairs(p.probes) do
            if not suitable(point,i==#p.probes and left>0.65) then return stop("blocked") end
        end
    end
    if delta>3 or not onRoute(p,origin) then return stop("offcourse") end
    if left>0.65 and not suitable(p.goal,true) then return stop("blocked") end
    -- The first measurement beyond the movement threshold is never proof
    -- of coming to rest, even when it was a tiny step past that threshold.
    local stable=p.moved and p.lastPos and distance(p.lastPos,origin)<0.08
    p.lastPos=origin
    local phase="ready"
    if delta>=0.25 then p.moved=true end
    if p.moved then
        phase="moving"
        if stable then
            phase=left<=0.45 and "arrived" or "short"
            if p.armed and not p.trace.motor.landed then return stop("unproven") end
            local measurements
            if p.trace and phase=="arrived" then
                local reason
                reason,measurements=step.Check(p.trace,t,origin,true)
                if reason then return stop(reason) end
            end
            M.Reset()
            local result=summary(p,phase,left,delta)
            if measurements then result.step=measurements end
            if observe and phase=="arrived" then result.view=changes(p.first,glance) end
            if p.view and result.view and not result.view.partial then
                landing={pair=pair,run=m.run,session=m.session,serial=m.serial,at=t,view=p.latest,
                    lead=lead,origin=origin,selected=1}
            end
            return result
        end
    end
    pcall(hint,p,m,other,left)
    return summary(p,phase,left,delta)
end

return M
