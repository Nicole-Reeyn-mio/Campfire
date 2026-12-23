-- Optional, single-player and strictly observational. No entity handles survive a poll.
-- "r" lists eligible seats. "v"/"n" observe the chosen avatars without/with local labels.
-- "t" is a one-shot, anonymous local comparison with an ordinary player-controlled member.
-- "k" rechecks just the two chosen identities before an explicitly confirmed report.
-- "w"/"u" sample manual activity for an avatar / a one-time comparison only.
-- "a"/"b" request a short approach / departure path, "c"/"d" for a guest.
-- "p"/"h" check manual progress with the in-game pointer hint off / on.
-- "j"/"q" also compare only this member's two views, hint off / on.
-- "s" prepares anonymous options, "f" continues after a verified landing,
-- "i" revalidates them and "x"/"y"
-- preview the chosen approach/departure. All five are read-only.
local M = {}
local traceOK, trace = pcall(function() return Ext.Require("TurnWatch.lua") end)
if traceOK and type(trace)=="table" and type(trace.Poll)=="function" and type(trace.Reset)=="function"
    and type(trace.Expire)=="function" and type(trace.Event)=="function" then M.Trace=trace end
local guideOK,guide=pcall(function() return Ext.Require("TrailGuide.lua") end)
if guideOK and type(guide)=="table" and type(guide.Poll)=="function" and type(guide.Reset)=="function"
    and type(guide.Expire)=="function" and guide.Ready then M.Guide=guide end
local request, reply = "Campfire/read-sight.txt", "Campfire/sight.json"
local previous, pendingAt, pendingTicket
local radius, scanLimit, showLimit = 12, 96, 12

local function fresh(epoch)
    local age = Ext.Timer.ClockEpoch() - epoch
    return age >= 0 and age <= 6
end

local function uuid(value)
    if not value then return nil end
    local s = tostring(value):sub(-36):lower()
    if #s == 36 and s:match("^%x%x%x%x%x%x%x%x%-%x%x%x%x%-%x%x%x%x%-%x%x%x%x%-%x%x%x%x%x%x%x%x%x%x%x%x$")
        and s ~= "00000000-0000-0000-0000-000000000000" then return s end
end

-- Non-secret, run-scoped labels for matching snapshots, never authorization for control.
-- Use exact floating-point integers here so 32-bit test Lua and 64-bit game Lua agree.
local function tag(scope, id)
    local text = scope .. ":" .. id
    local a, b, c = 1.0, 7.0, 11.0
    for i = 1, #text do
        local v = text:byte(i)
        a = (a * 131.0 + v) % 2147483647.0
        b = (b * 257.0 + v) % 2147483647.0
        c = (c * 521.0 + v) % 2147483647.0
    end
    return string.format("%08x%08x%08x", math.floor(a), math.floor(b), math.floor(c))
end

local function marker(raw)
    if type(raw) ~= "string" or #raw > 224 or raw == previous then return end
    local probe=raw:sub(-2)==":4"
    local pilot=probe or raw:sub(-2)==":3"
    local step=pilot or raw:sub(-2)==":2"
    if step then raw=raw:sub(1,-3) end
    local prefix, run = raw:match("^(.+:[wuabcdphjqsfixy]:[a-f0-9]+:[a-f0-9]+):([a-f0-9]+)$")
    if run and #run~=32 then return end
    raw=prefix or raw
    if #raw>190 then return end
    local epoch, ticket, session, serial, scope, mode, main, other =
        raw:match("^(%d+):([a-f0-9]+):(%d+%-%d+):(%d+):([a-f0-9]+):([rvntkwuabcdphjqsfixy]):([a-f0-9]+):([a-f0-9]+)$")
    if not epoch or #epoch > 11 or #ticket ~= 32 or #scope ~= 32 or #session > 42 or #serial > 10 then return end
    local route=mode:match("^[abcdphjqsfixy]$")~=nil
    if route and (not run or not M.Guide) then return end
    if step and (not route or not M.Guide.Step or not mode:match("^[phjq]$")) then return end
    if pilot and (mode~="j" or not M.Guide.Pilot) then return end
    if (mode=="w" or mode=="u") and (not run or not M.Trace) then return end
    if mode == "r" then
        if main ~= "0" or other ~= "0" then return end
    elseif #main ~= 24 or #other ~= 24 or main == other then return end
    if not fresh(tonumber(epoch)) then return end
    return { ticket=ticket, epoch=tonumber(epoch), session=session, serial=tonumber(serial),
        scope=scope, mode=mode, main=main, other=other, run=run, route=route, step=step, pilot=pilot, probe=probe }
end

local function finite(n)
    return type(n) == "number" and n >= -1000000 and n <= 1000000
end

local function flag(n)
    if n ~= 0 and n ~= 1 then error("query unavailable") end
    return n == 1
end

local function live(id)
    return flag(Osi.IsOnStage(id)) and not flag(Osi.IsDead(id))
end

local function ready(id, player)
    if not player or player.hp <= 0 or player.phase ~= "free" then return false end
    local e = Ext.Entity.Get(id)
    local ch = e and e.ServerCharacter
    return ch ~= nil and ch.InDialog == false and ch.LevelTransitionPending == false and live(id)
end

local function nameOf(display, id)
    local ok, label = pcall(display,id)
    if ok and type(label) == "string" and #label <= 180 then return label end
end

local function rosterFor(m, roster, display)
    local host = uuid(Osi.GetHostCharacter())
    if not host or not roster[host] then return nil, "host" end
    local user = Osi.GetReservedUserID(host)
    if type(user) ~= "number" or user == -65536 then return nil, "host" end
    local avatars = Osi.DB_Avatars:Get(nil)
    if not avatars or #avatars > 64 then return nil, "avatars" end
    local playable, index, ordered = {}, {}, {}
    for _, row in ipairs(avatars) do
        local id = uuid(row[1])
        if id then playable[id] = true end
    end
    if not playable[host] then return nil, "avatars" end
    for id, player in pairs(roster) do
        if uuid(id) and flag(Osi.IsPlayer(id)) and flag(Osi.IsPartyMember(id))
            and not flag(Osi.IsSummon(id)) and not flag(Osi.IsPartyFollower(id))
            and Osi.GetReservedUserID(id) == user and (id == host or flag(Osi.IsInPartyWith(host, id))) then
            local alias = tag(m.scope,id)
            if index[alias] then return nil, "ambiguous" end
            local entry = { slot=player.slot, ref=alias, host=id==host, avatar=playable[id]==true }
            if m.mode == "r" then
                entry.label = nameOf(display,id)
                local ok, selected = pcall(function() return Osi.IsControlled(id) end)
                entry.selected = ok and selected == 1
            end
            index[alias] = { id=id, seat=entry }
            ordered[#ordered+1] = entry
        end
    end
    local main = index[tag(m.scope,host)]
    if not main or #ordered > 16 then return nil, "avatars" end
    table.sort(ordered,function(a,b) return a.slot < b.slot end)
    return { list=ordered, main=main, byRef=index }
end

local function location(id)
    local x,y,z = Osi.GetPosition(id)
    local region = Osi.GetRegion(id)
    if not finite(x) or not finite(y) or not finite(z) or type(region) ~= "string" or region == "" then
        error("position unavailable")
    end
    return { pos={x,y,z}, region=region }
end

local function distance(a,b)
    local d = Osi.GetDistanceTo(a,b)
    if not finite(d) or d < 0 then error("distance unavailable") end
    return d
end

local function entityId(entity)
    local ok, id = pcall(function() return Ext.Entity.HandleToUuid(entity) end)
    if ok and uuid(id) then return uuid(id) end
    return uuid(entity.Uuid.EntityUuid)
end

local function nearby(observer, place, m, roster, display, aliases)
    local group = Ext.Entity.GetEntitiesAroundPosition(place.pos,radius,true,false)
    if not group then error("spatial query unavailable") end
    local seen, rows = {}, {}
    local partial = #group == 0 or #group > scanLimit
    local function inspect(entity)
        local id = entityId(entity)
        if not id then error("missing identity") end
        if seen[id] or roster[id] then return end
        seen[id] = true
        if not flag(Osi.IsCharacter(id)) or flag(Osi.IsPartyMember(id)) or not live(id) then return end
        local region = Osi.GetRegion(id)
        if type(region) ~= "string" or region == "" then error("region unavailable") end
        if region ~= place.region or flag(Osi.IsInvisible(id)) then return end
        local d = distance(observer,id)
        -- Distance alone never counts as perception. Both checks must succeed.
        if d > radius or not flag(Osi.HasLineOfSight(observer,id)) or not flag(Osi.CanSee(observer,id)) then return end
        local ref = tag(m.scope .. "/" .. m.session,id)
        if aliases[ref] and aliases[ref] ~= id then aliases.collision = true; return end
        aliases[ref] = id
        -- Round upward to keep exact 3/8 metre report boundaries.
        local item = {ref=ref, dm=math.ceil(d*10)}
        if m.mode == "n" then item.label = nameOf(display,id) end
        rows[#rows+1] = item
    end
    for n=1,math.min(#group,scanLimit) do
        if not pcall(inspect, group[n]) then partial=true end
    end
    table.sort(rows,function(a,b) return a.dm < b.dm or (a.dm == b.dm and a.ref < b.ref) end)
    while #rows > showLimit do table.remove(rows);partial=true end
    local result = {partial=partial, count=#rows}
    if #rows > 0 then result.seen=rows end
    return result
end

local function meeting(a,b)
    return not flag(Osi.IsInvisible(a)) and not flag(Osi.IsInvisible(b))
        and flag(Osi.HasLineOfSight(a,b)) and flag(Osi.HasLineOfSight(b,a))
        and flag(Osi.CanSee(a,b)) and flag(Osi.CanSee(b,a))
end

local function collect(data, roster, display, m)
    if data.session ~= m.session or data.serial ~= m.serial then return {status="changed"} end
    if data.status ~= "ok" then return {status="incomplete"} end
    if data.fighting and (not m.run or m.route) then return {status="busy"} end
    if Osi.GetUserCount() ~= 1 then return {status="users"} end
    if Osi.IsGameStateRunning() ~= 1 then return {status="busy"} end
    local people, problem = rosterFor(m,roster,display)
    if not people then return {status=problem} end
    if m.mode == "r" then return {status="roster", members=people.list} end
    -- Re-resolve *both* actors from this heartbeat. Never trust a slot, current selection or name.
    local main = people.main
    local other = people.byRef[m.other]
    if main.seat.ref ~= m.main or not other or other.seat.host then return {status="unbound"} end
    if m.route then
        if (m.pilot or m.mode:match("^[sfixy]$")) and (not M.Guide.Decisions or not other.seat.avatar) then return {status="unbound"} end
        if m.mode:match("^[abcd]$") and other.seat.avatar~=(m.mode=="a" or m.mode=="b") then return {status="unbound"} end
        if not ready(main.id,roster[main.id]) or not ready(other.id,roster[other.id])
            or not flag(Osi.IsGameStateRunning()) then return {status="busy"} end
        local a,b=location(main.id),location(other.id)
        if a.region~=b.region then return {status="region"} end
        local function glance(deciding)
            -- Only the selected member's own field of view. Keep transient
            -- identities within the server and reject truncated comparisons.
            local aliases={}
            local view=nearby(other.id,m.pilot and location(other.id) or b,m,roster,display,aliases)
            if view.partial or aliases.collision then return end
            local info={ids={},count=view.count,bands={},close=0,mid=0,far=0}
            for _,row in ipairs(view.seen or {}) do
                local id=aliases[row.ref]
                info.ids[id]=true
                if deciding then
                    local band=row.dm<=30 and "close" or row.dm<=80 and "mid" or "far"
                    info.bands[id]=band
                    info[band]=info[band]+1
                    if flag(Osi.IsEnemy(other.id,id)) or flag(Osi.IsInCombat(id)) then info.alert=true end
                end
            end
            return info
        end
        local evidence=M.Guide.Poll(m,main,other,a.pos,b.pos,a.region,glance)
        return {status="route",main=main.seat,other=other.seat,evidence=evidence}
    end
    if other.seat.avatar ~= (m.mode ~= "t" and m.mode ~= "u") then return {status="unbound"} end
    if m.run then
        local evidence=M.Trace.Poll(m,main.id,other.id,roster[other.id],data.fighting)
        return {status="trace",main=main.seat,other=other.seat,evidence=evidence}
    end
    if not ready(main.id,roster[main.id]) or not ready(other.id,roster[other.id]) then return {status="busy"} end
    if m.mode == "k" then return {status="verified", main=main.seat, other=other.seat} end
    local groups, linked = pcall(function() return flag(Osi.InSamePartyGroup(main.id,other.id)) end)
    if not groups then return {status="group"} end
    local positions, a,b = pcall(function() return location(main.id),location(other.id) end)
    if not positions then return {status="position"} end
    local together = a.region == b.region
    local pair = {status="view", main=main.seat, other=other.seat, linked=linked, sameRegion=together,mutual=false}
    if together then
        local ok,d=pcall(distance,main.id,other.id)
        if not ok then return {status="position"} end
        -- The desktop starts a separate leg at 8m, never just below 8m.
        pair.gap=math.floor(d*10)
        if d<=3 then
            local ok, seen=pcall(meeting,main.id,other.id)
            pair.mutual=ok and seen==true
        end
    end
    local aliases = {}
    local success=pcall(function()
        pair.mine = nearby(main.id,a,m,roster,display,aliases)
        pair.theirs = nearby(other.id,b,m,roster,display,aliases)
    end)
    if not success then return {status="spatial"} end
    if aliases.collision then return {status="ambiguous"} end
    return pair
end

local function expire()
    if not pendingAt then return end
    local raw=Ext.IO.LoadFile(reply)
    if raw and raw ~= "" and #raw<=32768 then
        local ok, old=pcall(Ext.Json.Parse,raw)
        if ok and type(old)=="table" and old.ticket==pendingTicket and not Ext.IO.SaveFile(reply,"{}") then return end
    end
    pendingAt,pendingTicket=nil,nil
end

function M.Reset()
    if M.Trace then M.Trace.Reset() end
    if M.Guide then M.Guide.Reset() end
    expire()
end

function M.Poll(data,roster,display)
    if M.Trace then M.Trace.Expire() end
    if M.Guide then M.Guide.Expire(data) end
    if pendingAt and not fresh(pendingAt) then expire() end
    local raw=Ext.IO.LoadFile(request)
    local m=marker(raw)
    if not m then return end
    local ok,out=pcall(collect,data,roster,display,m)
    if not ok then out={status="unavailable"} end
    if M.Trace and out.status~="trace" then M.Trace.Reset() end
    if M.Guide and out.status~="route" then M.Guide.Reset() end
    if not fresh(m.epoch) then return end
    out.version, out.ticket, out.session, out.serial, out.mode = 1,m.ticket,m.session,m.serial,m.mode
    if Ext.IO.SaveFile(reply,Ext.Json.Stringify(out)) then
        previous,pendingAt,pendingTicket=raw,m.epoch,m.ticket
    end
end

return M
