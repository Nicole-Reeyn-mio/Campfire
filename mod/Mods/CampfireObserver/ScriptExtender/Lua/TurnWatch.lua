-- Read-only, short-lived corroboration of one manually played step and one
-- main-hand attack. The desktop cannot supply a destination, spell or target.
-- Only scalar measurements and a closed set of verdicts leave this file.
local M, run = {}, nil
local function id(value)
    if not value then return nil end
    local s=tostring(value):sub(-36):lower()
    if s:match("^%x%x%x%x%x%x%x%x%-%x%x%x%x%-%x%x%x%x%-%x%x%x%x%-%x%x%x%x%x%x%x%x%x%x%x%x$")
        and s~="00000000-0000-0000-0000-000000000000" then return s end
end
local function finite(n) return type(n)=="number" and n>=-1000000 and n<=1000000 end
local function now() return Ext.Timer.MonotonicTime() end

function M.Reset() run=nil end
function M.Expire()
    if not run then return end
    local t=now()
    if t<run.last or t-run.last>2600 or t-run.start>120000 then M.Reset() end
end

-- Resolve by definition name, not translated text or a guessed resource UUID.
-- Missing/ambiguous definitions and non-scalar resources stay unknown.
local function readPools(actor)
    local pools=Ext.Entity.Get(actor).ActionResources.Resources
    local values,seen={},{}
    for key, rows in pairs(pools) do
        local d=Ext.StaticData.Get(key,"ActionResource")
        local name=d and d.Name
        if name=="Movement" or name=="ActionPoint" then
            if seen[name] then values[name]=nil
            elseif #rows==1 then
                local n=rows[1].Amount
                if finite(n) and n>=0 and n<=1000 then
                    if name=="Movement" then values[name]=math.floor(n*100)
                    elseif n==math.floor(n) then values[name]=math.floor(n) end
                end
            end
            seen[name]=true
        end
    end
    return values
end
local function pools(actor)
    local ok,out=pcall(readPools,actor)
    if ok then return out end
    return {}
end

local function available(actor)
    local e=Ext.Entity.Get(actor)
    local c=e and e.ServerCharacter
    return c and c.InDialog==false and c.LevelTransitionPending==false and e.Health and e.Health.Hp>0
        and Osi.IsOnStage(actor)==1 and Osi.IsDead(actor)==0
end
local function focus(s)
    if not available(s.main) or not available(s.actor) then return "busy" end
    if Osi.IsControlled(s.actor)~=1 then return "pick" end
    local fighting=Osi.IsInCombat(s.actor)
    if fighting==0 then
        if Osi.IsInForceTurnBasedMode(s.actor)==0 then return "free" end
        return "wait"
    end
    if fighting~=1 then return "unknown" end
    local tb=Ext.Entity.Get(s.actor).TurnBased
    if not tb or not id(tb.Combat) then return "unknown" end
    if tb.IsActiveCombatTurn~=true or tb.CanActInCombat~=true or tb.RequestedEndTurn~=false
        or tb.TurnActionsCompleted~=false then return "wait" end
    return "active",id(tb.Combat)
end
local function position(actor)
    local x,y,z=Osi.GetPosition(actor)
    local region=Osi.GetRegion(actor)
    if finite(x) and finite(y) and finite(z) and type(region)=="string" and region~="" then
        return {x=x,y=y,z=z,region=region}
    end
end
local function distance(a,b)
    return math.sqrt((a.x-b.x)^2+(a.y-b.y)^2+(a.z-b.z)^2)
end
local function step(s,remaining)
    if s.step then return "recorded" end
    -- The last centimetre may exhaust the actor's movement. Test the
    -- ability to move at the anchor, not only after consuming the budget.
    if not s.anchor and Osi.CanMove(s.actor)~=1 then return "blocked" end
    local point=position(s.actor)
    if not point then s.anchor=nil;return "unknown" end
    local base=s.anchor
    if not base or base.origin.region~=point.region then
        if base and Osi.CanMove(s.actor)~=1 then s.anchor=nil;return "blocked" end
        s.anchor={origin=point,last=point,before=remaining}
        return "watch"
    end
    local delta=distance(base.last,point)
    base.last=point
    if base.skipped then
        if delta<0.08 then s.anchor=nil end
        return "far"
    end
    local d=distance(base.origin,point)
    if Osi.CanMove(s.actor)~=1 and (not s.combat or remaining~=0 or d<0.25) then
        s.anchor=nil;return "blocked"
    end
    if d>3 then base.skipped=true;return "far" end
    if d<0.25 then
        if delta<0.08 then base.before=remaining end
        return "watch"
    end
    if delta>=0.08 then return "moving" end
    local cm=math.ceil(d*100)
    local record={cm=cm,combat=s.combat~=nil}
    if s.combat then
        if not base.before or not remaining then s.anchor=nil;return "unknown" end
        if base.before<cm then s.anchor=nil;return "spent" end
        record.before,record.after=base.before,remaining
    end
    s.step=record
    s.anchor=nil
    return "recorded"
end

local function validStory(story)
    return type(story)=="number" and story>0 and story<=2147483647 and story==math.floor(story)
end
-- An initially unverified target must not become a verified strike because a
-- second callback for the same action is easier to match. Keep refusals, too.
-- A false entry denotes another prototype or a conflicting/absent target.
local function repeated(s,story,target)
    if not validStory(story) then return false end
    local first=s.targets[story]
    if first~=nil then
        if first~=target then
            s.targets[story]=false
            s.aim=nil
            s.check="ambiguous"
        end
        return true
    end
    if s.count>=64 then s.check="unknown";return true end
    s.count=s.count+1
    s.targets[story]=target
    return false
end
local function aim(s,target,story)
    if not validStory(story) then return "link" end
    local state,combat=focus(s)
    if state~="active" or not combat or s.combat~=combat then return "turn" end
    if not s.points then return "unknown" end
    if s.points<1 then return "spent" end
    if not id(Osi.GetEquippedWeapon(s.actor)) then return "weapon" end
    if not target or target==s.actor or target==s.main or Osi.IsCharacter(target)~=1
        or Osi.IsPartyMember(target)~=0 or Osi.IsPlayer(target)~=0 or not available(target)
        or Osi.IsInCombat(target)~=1 or id(Ext.Entity.Get(target).TurnBased.Combat)~=combat
        or Osi.IsEnemy(s.actor,target)~=1 or Osi.IsAlly(s.actor,target)~=0 then return "target" end
    local region=Osi.GetRegion(s.actor)
    if type(region)~="string" or region=="" or Osi.GetRegion(target)~=region
        or Osi.IsInvisible(target)~=0 or Osi.CanSee(s.actor,target)~=1
        or Osi.HasLineOfSight(s.actor,target)~=1 then return "hidden" end
    local d=Osi.GetDistanceTo(s.actor,target)
    if not finite(d) or d<0 or d>1.5 then return "range" end
    s.aim={story=story,target=target,at=now(),before=s.points}
    return "seen"
end
local function finishAim(s)
    local a=s.aim
    if not a then return end
    s.strike={before=a.before,after=a.after,damage=a.damage==true,zero=a.zero==true,miss=a.miss==true}
    s.aim=nil
end
local function breakTurn(s)
    finishAim(s)
    s.anchor,s.points,s.combat=nil,nil,nil
end

-- Only a positive story ID, the exact actor (not just owner), the exact
-- target and the base main-hand prototype may be associated with a result.
function M.Event(name,one,two,three,four,five,six,seven)
    if not run then return end
    M.Expire()
    local s=run
    if not s then return end
    if name=="TurnEnded" or name=="TurnStarted" or name=="EnteredCombat" or name=="LeftCombat" then
        if id(one)==s.actor then breakTurn(s) end
        return
    end
    if name=="CastSpell" and id(one)==s.actor then
        -- A spell may move its caster. Never bridge a displacement across
        -- that event, or borrow an action-point sample from another cast.
        s.anchor=nil
        if s.aim and five~=s.aim.story then s.aim.after=nil;finishAim(s) end
        if two~="Target_MainHandAttack" then
            s.points=nil
            if not s.strike then repeated(s,five,false) end
        end
        return
    end
    if s.strike then return end
    if name=="UsingSpellOnTarget" and id(one)==s.actor then
        if s.aim and six~=s.aim.story then s.aim.after=nil;finishAim(s);return end
        local target=three=="Target_MainHandAttack" and id(two) or false
        if repeated(s,six,target) then return end
        if three~="Target_MainHandAttack" then s.points=nil;return end
        if Osi.GetUserCount()~=1 or Osi.IsGameStateRunning()~=1 or id(Osi.GetHostCharacter())~=s.main
            or Osi.IsPartyMember(s.actor)~=1 or Osi.IsPlayer(s.actor)~=1
            or Osi.GetReservedUserID(s.actor)~=Osi.GetReservedUserID(s.main) then M.Reset();return end
        local ok,check=pcall(aim,s,target,six)
        s.check=ok and check or "unknown"
    elseif s.aim and (name=="AttackedBy" or name=="MissedBy") then
        local a=s.aim
        if id(one)~=a.target or id(three)~=s.actor or id(two)~=s.actor then return end
        if name=="MissedBy" and four==a.story then a.miss=true end
        if name=="AttackedBy" and seven==a.story and six=="Attack" and finite(five) then
            if five>0 then a.damage=true elseif five==0 then a.zero=true end
        end
    end
end

function M.Poll(m,main,actor,member,fighting)
    M.Expire()
    local t=now()
    local identity=table.concat({m.run,m.scope,m.session,m.serial,main,actor,m.mode},":")
    if not run or run.key~=identity then
        run={key=identity,main=main,actor=actor,start=t,check="watch",targets={},count=0}
    end
    local s=run
    s.last=t
    local state,combat=focus(s)
    if state=="active" and (not fighting or member.phase~="active")
        or state=="free" and (fighting or member.phase~="free") then state,combat="wait",nil end
    if combat~=s.combat or (state~="active" and state~="free") then breakTurn(s) end
    s.combat=combat
    local resources=combat and pools(actor) or {}
    s.points=resources.ActionPoint
    if s.aim then
        if not s.aim.sampled then s.aim.after=s.points;s.aim.sampled=true end
        if t-s.aim.at>=2000 then finishAim(s) end
    end
    local travel=s.step and "recorded" or "wait"
    if state=="free" or state=="active" then
        local ok,result=pcall(step,s,resources.Movement)
        if not ok then s.anchor=nil;travel="unknown" else travel=result end
    end
    return {focus=state,travel=travel,step=s.step,check=s.aim and "pending" or s.check,strike=s.strike}
end

return M
