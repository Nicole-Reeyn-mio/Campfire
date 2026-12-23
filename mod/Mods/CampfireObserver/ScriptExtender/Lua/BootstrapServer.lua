-- Server side, single-player preview. No game commands or persistent variables.
local path = "Campfire/state.json"
local generation = 0
-- A missing optional module must not disable the existing party and battle feed.
local hasView, view = pcall(function() return Ext.Require("Perspective.lua") end)
local hasRoam, roam = pcall(function() return Ext.Require("Roam.lua") end)
hasRoam=hasView and hasRoam and type(roam)=="table" and type(roam.Poll)=="function" and type(roam.Reset)=="function"
hasView = hasView and type(view) == "table" and type(view.Poll) == "function"
local trace = hasView and view.Trace
-- CAMPFIRE_WALK_SERVER (only the separate lab build adds the experiment)

local function turn(id, entity)
    local combat = Osi.IsInCombat(id)
    if combat == 1 then
        local active = entity.TurnBased and entity.TurnBased.IsActiveCombatTurn
        if active == true then return "active" end
        if active == false then return "waiting" end
        return "combat"
    end
    if combat == 0 then
        local forced = Osi.IsInForceTurnBasedMode(id)
        if forced == 1 then return "forced" end
        if forced == 0 then return "free" end
    end
    return "unknown"
end

local function member(id)
    local entity = Ext.Entity.Get(id)
    local health = entity and entity.Health
    if not health or health.MaxHp <= 0 then return nil end
    local ok, phase = pcall(turn, id, entity)
    return { hp = health.Hp, max = health.MaxHp, phase = ok and phase or "unknown" }
end

-- Osiris may include a template prefix on a character UUID.
local function key(id)
    return string.lower(string.sub(tostring(id), -36))
end

-- Keep GUIDs in Lua only. Switching the selected character must not renumber the party.
local slots, nextSlot, roster = {}, 0, {}
local function identify(id, info)
    local k = key(id)
    if not slots[k] then
        nextSlot = nextSlot + 1
        slots[k] = nextSlot
    end
    info.slot = slots[k]
    return info
end

local function snapshot()
    local host = Osi.GetHostCharacter()
    local first = host and member(host)
    if not first then return { version = 2, status = "loading" } end
    local team = { identify(host, first) }
    local seen = { [key(host)] = true }
    local ok, rows = pcall(function() return Osi.DB_PartyMembers:Get(nil) end)
    local complete = false
    if ok and rows then
        local others = {}
        for _, row in ipairs(rows) do
            local id = row[1]
            if key(id) == key(host) then complete = true end
            if id and not seen[key(id)] then
                seen[key(id)] = true
                others[#others + 1] = id
            end
        end
        table.sort(others, function(a,b) return key(a) < key(b) end)
        for _, id in ipairs(others) do
            local valid, info = pcall(member, id)
            if valid and info and #team < 16 then
                team[#team + 1] = identify(id, info)
            else
                complete = false
            end
        end
    end
    table.sort(team, function(a,b) return a.slot < b.slot end)
    return { version = 2, status = complete and "ok" or "partial", party = team }
end

-- Resolve display names synchronously. Never keep entity references past a callback.
local function clean(s)
    if type(s) ~= "string" or #s > 180 then return nil end
    s = s:gsub("<[^>]+>", ""):gsub("[%c]+"," "):match("^%s*(.-)%s*$")
    if s == "" or s:match("^h[%da-fA-Fg]+$") or s:match("%x%x%x%x%x%x%x%x%-%x%x%x%x%-") then return nil end
    return s
end

local function attempt(fn)
    local ok, text = pcall(fn)
    if ok then return clean(text) end
end

local function translated(value)
    if not value then return nil end
    return attempt(function() return value:Get() end)
        or attempt(function() return Ext.Loca.GetTranslatedString(value.Handle.Handle, "") end)
        or attempt(function() return Ext.Loca.GetTranslatedString(value, "") end)
end

local function display(id)
    return attempt(function() return Ext.Entity.Get(id).CustomName.Name end)
        or attempt(function() return translated(Ext.Entity.Get(id).DisplayName.NameKey) end)
        or attempt(function() return translated(Ext.Entity.Get(id).DisplayName.Name) end)
        or attempt(function() return translated(Osi.GetDisplayName(id)) end)
end

local function statName(stat)
    return attempt(function() return translated(Ext.Stats.Get(stat).DisplayName) end)
end

-- Actor and action numbers are local to a battle. Raw identifiers never leave Lua.
local battle, started, dirty, active, combats, missed
local actors, actions, serial, memberships = {}, {}, 0, {}
local recent, ended, session, sequence = {}, nil, nil, 0
local seenCombat = {}
local replay
local limited = false
local function record(kind, slot, before, after, details)
    local events = battle.events
    if #events >= 200 then
        table.remove(events, 1)
        battle.trimmed = true
    end
    local row = details or {}
    row.t = math.floor((Ext.Timer.MonotonicTime() - started) / 1000)
    row.kind, row.slot, row.a, row.b = kind, slot, before, after
    events[#events+1] = row
    dirty = true
end

local function actor(id)
    if not id then return nil end
    local k = key(id)
    if k == "" or k == "00000000-0000-0000-0000-000000000000" then return nil end
    if actors[k] then return actors[k] end
    if #battle.actors >= 128 then battle.limited = true; return nil end
    local n = slots[k] or (10001 + #battle.actors)
    actors[k] = n
    battle.actors[#battle.actors+1] = { n=n, label=display(id) }
    return n
end

local function flush()
    if not dirty then return end
    if Ext.IO.SaveFile("Campfire/battle.json", Ext.Json.Stringify(battle)) then dirty = false end
end

local function beginBattle()
    if battle and not battle.closed then return end
    started, active, combats, missed = Ext.Timer.MonotonicTime(), {}, {}, false
    actors, actions, serial = {}, {}, 0
    sequence = sequence + 1
    ended, seenCombat = nil, {}
    battle = { serial = sequence, session = session, version = 2, actors = {}, closed = false, trimmed = false, limited = limited, events = {} }
    record("begin")
    replay()
    actions = {}
    local ordered = {}
    for k, p in pairs(roster) do
        actor(k)
        ordered[#ordered+1] = p
        if memberships[k] then combats[memberships[k]] = true end
    end
    table.sort(ordered, function(a,b) return a.slot < b.slot end)
    for _, p in ipairs(ordered) do record("member", p.slot, p.hp, p.max) end
end

local function finish(kind)
    if not battle or battle.closed then return end
    record(kind)
    battle.closed = true
    if kind == "end" then ended = Ext.Timer.MonotonicTime() end
end

local function health(p, hp, max)
    if not hp or not max or hp < 0 or hp > max or max <= 0 then return end
    if battle and not battle.closed then
        if p.max ~= max then record("limit", p.slot, p.max, max) end
        if p.hp ~= hp then record("hp", p.slot, p.hp, hp) end
    end
    p.hp, p.max = hp, max
end

local function action(p, on, sampled)
    if on == (active[p.slot] == true) then return end
    active[p.slot] = on
    if sampled then
        record(on and "seen" or "idle", p.slot)
    else
        record(on and "turn" or "done", p.slot)
    end
end

-- Event callbacks can run several times between heartbeats.
local function listen(name, arity, fn)
    local ok = pcall(function()
        Ext.Osiris.RegisterListener(name, arity, "after", function(...)
            -- A failed optional comparison must never drop a battle event.
            if trace and not pcall(trace.Event,name,...) then pcall(trace.Reset) end
            local success = pcall(fn, ...)
            if not success then missed = true end
        end)
    end)
    if not ok then limited = true end
end

listen("EnteredCombat", 2, function(id, combat)
    memberships[key(id)] = key(combat)
    if not roster[key(id)] then return end
    beginBattle()
    combats[key(combat)] = true
end)
listen("LeftCombat", 2, function(id, combat)
    if memberships[key(id)] == key(combat) then
        if battle and not battle.closed and combats[key(combat)] then seenCombat[key(id)] = true end
        memberships[key(id)] = nil
    end
end)
listen("CombatRoundStarted", 2, function(combat, round)
    if battle and not battle.closed and combats[key(combat)] then
        record("round", nil, round)
    end
end)
listen("TurnStarted", 1, function(id)
    local p = roster[key(id)]
    if not p then return end
    beginBattle()
    action(p, true, false)
end)
listen("TurnEnded", 1, function(id)
    local p = roster[key(id)]
    if p and battle and not battle.closed then action(p, false, false) end
end)
listen("HitpointsChanged", 2, function(id)
    local p = roster[key(id)]
    if not p then return end
    local e = Ext.Entity.Get(id)
    if e and e.Health then health(p, e.Health.Hp, e.Health.MaxHp) end
end)

local function related(id)
    if not id then return false end
    local k = key(id)
    return roster[k] or combats[memberships[k]]
end

local function relevant(source, target, owner)
    if battle and not battle.closed then
        return related(source) or related(target) or related(owner)
    end
    return roster[key(source)] or roster[key(target)] or roster[key(owner)]
end

-- Reuse a label only when Osiris supplies the same positive story action ID.
-- Never join a nearby HP delta, item use or death to an action by time alone.
local function append(kind, source, target, story, name, amount, owner, cause, edge)
    local link
    if type(story) == "number" and story > 0 then
        if not actions[story] then
            serial = serial + 1
            actions[story] = serial
        end
        link = actions[story]
    end
    local src, dst, parent = actor(source), actor(target), actor(owner)
    if parent == src then parent = nil end
    record(kind, nil, amount, nil, { src=src, dst=dst, link=link, label=clean(name),
        owner=parent, cause=clean(cause), edge=edge })
end

-- Keep adjacent callbacks separate from combat totals and action IDs.
replay = function()
    for _, v in ipairs(recent) do
        if started - v.time <= 8000 then
            append(v.kind, v.src, v.dst, nil, v.label, v.amount, v.owner, nil, "before")
        end
    end
    recent = {}
end

local function detail(kind, source, target, story, name, amount, owner, cause)
    if battle and not battle.closed then
        append(kind, source, target, story, name, amount, owner, cause)
        return
    end
    local now = Ext.Timer.MonotonicTime()
    if ended and now - ended <= 15000 and (kind == "up" or kind == "death"
        or kind == "use" or kind == "cast" or kind == "aim" or kind == "status") then
        local tail = table.remove(battle.events)
        append(kind, source, target, nil, name, amount, owner, cause, "after")
        local extra = battle.events[#battle.events]
        extra.delay, extra.t = extra.t - tail.t, tail.t
        if #battle.events >= 200 then table.remove(battle.events,1); battle.trimmed = true end
        battle.events[#battle.events+1] = tail
    else
        if #recent >= 24 then table.remove(recent,1) end
        recent[#recent+1] = {time=now,kind=kind,src=source,dst=target,label=name,amount=amount,owner=owner}
    end
end

listen("UsingSpellOnTarget", 6, function(id, target, spell, _, _, story)
    if relevant(id, target) then detail("aim", id, target, story, statName(spell) or spell) end
end)
listen("CastSpell", 5, function(id, spell, _, _, story)
    if relevant(id) then detail("cast", id, nil, story, statName(spell) or spell) end
end)
listen("AttackedBy", 7, function(target, owner, source, damageType, amount, cause, story)
    if relevant(source, target, owner) then
        detail("attack", source, target, story, damageType, amount, owner, cause)
    end
end)
listen("MissedBy", 4, function(target, owner, source, story)
    if relevant(source, target, owner) then detail("miss", source, target, story, nil, nil, owner) end
end)
listen("TemplateUseFinished", 4, function(id, template, item, success)
    if not relevant(id) then return end
    local name = display(item) or attempt(function()
        return translated(Ext.Template.GetTemplate(key(template)).DisplayName)
    end)
    detail(success == 1 and "use" or "fail", id, nil, nil, name)
end)
listen("StatusApplied", 4, function(target, status, source, story)
    if not clean(status) or not relevant(source, target) then return end
    -- Skip hidden internal status flags with no display name.
    local name = statName(status)
    if name then detail("status", source, target, story, name) end
end)
listen("DownedChanged", 2, function(id, down)
    if relevant(id) then detail(down == 1 and "down" or "up", id) end
end)
listen("Died", 1, function(id)
    if relevant(id) or ((seenCombat[key(id)] or actors[key(id)]) and battle and (not battle.closed
        or (ended and Ext.Timer.MonotonicTime() - ended <= 15000))) then detail("death", id) end
end)

local function observe(data)
    if data.status ~= "ok" then
        if battle and not battle.closed then missed = true end
        roster = {}
        return
    end
    local bySlot, fresh, fighting, uncertain = {}, {}, false, false
    for _, p in ipairs(data.party) do
        bySlot[p.slot] = p
        if p.phase == "unknown" then uncertain = true end
        if p.phase == "active" or p.phase == "waiting" or p.phase == "combat" then
            fighting = true
        end
    end
    for k, slot in pairs(slots) do fresh[k] = bySlot[slot] end
    local previous = roster
    roster = fresh
    if fighting and (not battle or battle.closed) then
        beginBattle()
        previous = fresh
    end
    if not battle or battle.closed then return end
    if missed then record("gap"); missed = false end
    for k, p in pairs(previous) do
        if not fresh[k] then
            record("absent", p.slot)
            active[p.slot] = nil
        end
    end
    for k, p in pairs(fresh) do
        local old = previous[k]
        if not old then actor(k); record("member", p.slot, p.hp, p.max)
        else health(old, p.hp, p.max) end
        if p.phase == "active" or p.phase == "waiting" then
            action(p, p.phase == "active", true)
        end
    end
    if not fighting and not uncertain then finish("end") end
end

local function reset()
    generation = generation + 1
    if hasView then pcall(view.Reset) end
    if hasRoam then pcall(roam.Reset) end
    recent, ended, sequence, seenCombat = {}, nil, 0, {}
    session = tostring(Ext.Timer.MonotonicTime()) .. "-" .. generation
    pcall(finish, "interrupted")
    pcall(flush)
    slots, nextSlot, roster = {}, 0, {}
    memberships, actors, actions = {}, {}, {}
    battle, dirty = nil, false
end

local function write(data,observed)
    data.session = session
    data.serial = sequence
    data.fighting = battle ~= nil and not battle.closed
    if hasView then data.perspective = 1 end
    if hasRoam then
        data.roam=1
        if observed then pcall(roam.Poll,data,roster) else pcall(roam.Reset) end
    end
    if trace then data.turnTrace = 1 end
    if hasView and view.Guide then
        data.routeGuide=1
        if view.Guide.Decisions then data.trailChoice=1 end
        if view.Guide.Step then data.stepWatch=1 end
        if view.Guide.Pilot then data.walkLab=1 end
        if view.Guide.Hints then data.routeHint=1 end
    end
    return Ext.IO.SaveFile(path, Ext.Json.Stringify(data))
end

Ext.Events.SessionLoading:Subscribe(function()
    reset()
    pcall(write, { version = 2, status = "loading" })
end)

Ext.Events.SessionLoaded:Subscribe(function()
    reset()
    local current = generation
    local function sample()
        if current ~= generation then return end
        local ok, data = pcall(snapshot)
        if not ok then data = { version = 2, status = "error" } end
        local observed = pcall(observe, data)
        if not observed then missed = true end
        local written, saved = pcall(write, data, observed)
        if hasRoam and (not written or not saved) then pcall(roam.Reset) end
        pcall(flush)
        if hasView and observed and written and saved then pcall(view.Poll, data, roster, display) end
        Ext.Timer.WaitForRealtime(1000, sample)
    end
    sample()
end)
