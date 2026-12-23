-- One manual snapshot of the native UI. Never hold a Noesis reference between callbacks.
local request = "Campfire/read-log.txt"
local result = "Campfire/game-log.json"
local last, generation = nil, 0
local loadedHint,hint=pcall(function() return Ext.Require("TrailHint.lua") end)
local function resetHint()
    if loadedHint and type(hint)=="table" and hint.Reset then pcall(hint.Reset) end
end
local function reply(ticket, status, lines, skipped, clipped)
    Ext.IO.SaveFile(result, Ext.Json.Stringify({
        version = 1, ticket = ticket, status = status, lines = lines,
        skipped = skipped or 0, clipped = clipped or false
    }))
end

local function findLog()
    local root = Ext.UI.GetRoot()
    if not root then return nil end
    local ok, direct = pcall(function() return root:Find("CombatLog") end)
    if ok and direct then return direct end
    -- Named controls can be inside a nested namescope.
    local budget = 3500
    local function visit(node, depth)
        if not node or depth > 64 or budget <= 0 then return nil end
        budget = budget - 1
        if node.Name == "CombatLog" then return node end
        for i = 1, math.min(node.ChildrenCount or 0, budget) do
            if budget <= 0 then break end
            local good, found = pcall(function() return visit(node:Child(i), depth+1) end)
            if good and found then return found end
        end
    end
    return visit(root, 0)
end

local function textOf(entry)
    local text = entry.CtxTransText
    if not text or type(text.Text) ~= "string" then return nil end
    local params = {}
    if text.Params then
        for i, part in ipairs(text.Params) do
            if i > 64 then break end
            if type(part.Text) == "string" then params[i] = part.Text end
        end
    end
    local line = text.Text:gsub("%[(%d+)%]", function(n) return params[tonumber(n)] end)
    line = line:gsub("<[A-Za-z/][^>]*>", ""):gsub("[%c]+"," "):match("^%s*(.-)%s*$")
    if #line == 0 or #line > 1800 then return nil end
    return line
end

local function collect()
    local panel = findLog()
    if not panel then return "missing" end
    local entries = panel.DataContext.Data.CombatLog.Entries
    if not entries then return "unavailable" end
    local list, skipped, clipped, size = {}, 0, false, 0
    for i, entry in ipairs(entries) do
        if i > 4096 then clipped = true; break end
        local ok, line = pcall(textOf,entry)
        if ok and line then
            list[#list+1] = line
            size = size + #line
            while #list > 120 or size > 48000 do
                size = size - #table.remove(list,1)
                clipped = true
            end
        else
            skipped = skipped + 1
        end
    end
    if #list == 0 then return skipped > 0 and "unavailable" or "empty" end
    return "ok", list, skipped, clipped
end

local function recent(epoch)
    local age = Ext.Timer.ClockEpoch() - epoch
    return age >= 0 and age <= 8
end

local function poll(session)
    local raw = Ext.IO.LoadFile(request)
    if not raw or raw == last or #raw > 48 then return end
    local stamp, ticket = raw:match("^(%d+):([0-9a-f]+)$")
    if not stamp or #ticket ~= 32 or not recent(tonumber(stamp)) then return end
    last = raw
    Ext.UI.Defer(function()
        if session ~= generation or not recent(tonumber(stamp)) then return end
        local ok, status, lines, skipped, clipped = pcall(collect)
        if ok then reply(ticket, status, lines, skipped, clipped)
        else reply(ticket, "unavailable") end
    end)
end
Ext.Events.SessionLoading:Subscribe(function() generation = generation + 1;resetHint() end)
Ext.Events.SessionLoaded:Subscribe(function()
    generation = generation + 1
    resetHint()
    local session = generation
    local function check()
        if session ~= generation then return end
        pcall(poll, session)
        Ext.Timer.WaitForRealtime(1000, check)
    end
    check()
end)
