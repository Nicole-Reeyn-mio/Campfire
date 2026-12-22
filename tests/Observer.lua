-- Run from the project root with Lua 5.3+ or Fengari. No game or real file writes.
local loading, loaded, nextSample, last, battle
local callbacks, ms, saves = {}, 0, 0
local function copy(data)
    if type(data) ~= "table" then return data end
    local out = {}
    for k, v in pairs(data) do out[k] = copy(v) end
    return out
end
local function event(set)
    return { Subscribe = function(_, callback) set(callback) end }
end
local host = "aaaaaaaa-aaaa-4aaa-aaaa-aaaaaaaaaaaa"
local ally = "bbbbbbbb-bbbb-4bbb-bbbb-bbbbbbbbbbbb"
local entity = { Health = { Hp = 12, MaxHp = 12 }, TurnBased = { IsActiveCombatTurn = true } }
local other = { Health = { Hp = 10, MaxHp = 10 }, TurnBased = { IsActiveCombatTurn = false } }
local enemy = "cccccccc-cccc-4ccc-accc-cccccccccccc"
local second = "dddddddd-dddd-4ddd-addd-dddddddddddd"
local actors = {
    [host]=entity, [ally]=other,
    [enemy]={CustomName={Name="测试敌人"}},[second]={CustomName={Name="测试敌人"}}
}
entity.CustomName={Name="测试队长"}
other.DisplayName={NameKey={Get=function() return "测试伙伴" end}}
local arities = {
    EnteredCombat=2, LeftCombat=2, CombatRoundStarted=2, TurnStarted=1, TurnEnded=1,
    HitpointsChanged=2, UsingSpellOnTarget=6, CastSpell=5, AttackedBy=7, MissedBy=4,
    TemplateUseFinished=4, StatusApplied=4, DownedChanged=2, Died=1
}
local mode = "free"
Osi = {
    GetHostCharacter = function() return host end,
    DB_PartyMembers = { Get = function()
        return {{ "S_Test_" .. host }, { ally }, { ally }}
    end },
    IsInCombat = function() return mode == "combat" and 1 or 0 end,
    IsInForceTurnBasedMode = function() return mode == "forced" and 1 or 0 end
}
Ext = {
    Entity = { Get = function(id) return actors[id:sub(-36)] end },
    Template={GetTemplate=function() return {DisplayName={Get=function() return "测试药水" end}} end},
    Stats={Get=function(stat)
        if stat=="HIDDEN" then return nil end
        return {DisplayName={Handle={Handle=stat}}}
    end},
    Loca={GetTranslatedString=function(handle)
        return ({fire="测试火焰",burn="测试灼烧"})[handle]
    end},
    Osiris = { RegisterListener = function(name, count, when, fn)
        assert(when == "after" and count == arities[name])
        callbacks[name] = fn
    end },
    Events = {
        SessionLoading = event(function(f) loading = f end),
        SessionLoaded = event(function(f) loaded = f end)
    },
    Json = { Stringify = copy },
    IO = { SaveFile = function(path, data)
        if path == "Campfire/state.json" then last = data
        elseif path == "Campfire/battle.json" then battle = data; saves = saves + 1
        else error("unexpected file") end
        return true
    end },
    Timer = { MonotonicTime = function() return ms end, WaitForRealtime = function(delay, f)
        assert(delay == 1000)
        nextSample = function() ms = ms + delay; f() end
    end }
}
dofile("mod/Mods/CampfireObserver/ScriptExtender/Lua/BootstrapServer.lua")
for name in pairs(arities) do assert(callbacks[name],name) end
loading()
assert(last.status == "loading")
loaded()
assert(last.version == 2 and last.status == "ok" and #last.party == 2)
assert(last.party[1].hp == 12 and last.party[1].phase == "free" and not last.party[1].id)
assert(last.party[1].slot==1 and last.party[2].slot==2)
Osi.GetHostCharacter = function() return ally end
nextSample()
assert(last.party[1].hp==12 and last.party[2].hp==10 and last.party[2].slot==2)
Osi.GetHostCharacter = function() return host end
callbacks.EnteredCombat("unrelated", "outside")
callbacks.TurnStarted("unrelated")
nextSample()
assert(not battle)
entity.Health.Hp = 4
mode = "combat"
nextSample()
assert(last.party[1].hp == 4 and last.party[1].phase == "active")
entity.TurnBased.IsActiveCombatTurn = false
nextSample()
assert(last.party[1].phase == "waiting")
mode = "forced"
entity.Health.Hp = 9
nextSample()
assert(last.party[1].hp == 9 and last.party[1].phase == "forced")
assert(battle.closed and battle.events[1].kind=="begin" and battle.events[#battle.events].kind=="end")
local stored = saves
nextSample()
assert(saves==stored)
local old = nextSample
loading()
old()
assert(last.status == "loading")
loaded()
assert(last.status == "ok")
local db = Osi.DB_PartyMembers
Osi.DB_PartyMembers = nil
nextSample()
assert(last.status == "partial" and #last.party == 1)
Osi.GetHostCharacter = function() error("unavailable") end
nextSample()
assert(last.status == "error")
Osi.GetHostCharacter = function() return host end
nextSample()
assert(last.party[1].hp == 9)
Osi.DB_PartyMembers = db
nextSample()
assert(saves==stored)

-- Every callback below happens within the same one-second window.
callbacks.EnteredCombat("S_Test_"..host, "fight")
callbacks.CombatRoundStarted("outside", 132)
callbacks.CombatRoundStarted("fight", 1)
callbacks.TurnStarted(host)
entity.Health.Hp = 4
callbacks.HitpointsChanged(host, 33)
entity.Health.Hp = 9
callbacks.HitpointsChanged(host, 75)
callbacks.TurnEnded(host)
callbacks.TurnStarted(ally)
callbacks.TurnEnded(ally)
callbacks.CombatRoundStarted("fight", 2)
mode = "combat"
nextSample()
assert(not battle.closed and not battle.trimmed and not battle.limited)
local kinds = {}
for _, row in ipairs(battle.events) do
    kinds[#kinds+1] = row.kind
    for k,v in pairs(row) do assert(k=="kind" or type(v)=="number") end
end
assert(table.concat(kinds,",")=="begin,member,member,round,turn,hp,hp,done,turn,done,round")
assert(battle.events[6].a==9 and battle.events[6].b==4 and battle.events[7].b==9)
assert(battle.events[9].slot==2 and battle.events[11].a==2)
assert(battle.events[5].t==battle.events[11].t)
local updates=saves
nextSample()
assert(saves==updates)
Osi.DB_PartyMembers = nil
nextSample()
assert(not battle.closed)
Osi.DB_PartyMembers = db
nextSample()
assert(battle.events[12].kind=="gap")
for i = 1, 110 do callbacks.TurnStarted(host); callbacks.TurnEnded(host) end
nextSample()
assert(battle.trimmed and #battle.events==200)
loading()
assert(battle.closed and battle.events[200].kind=="interrupted")
mode = "free"
loaded()
assert(battle.events[200].kind=="interrupted")
callbacks.EnteredCombat(host,"next")
callbacks.TurnStarted(host)
callbacks.TurnEnded(host)
nextSample()
assert(battle.closed and #battle.events==6 and not battle.trimmed)
assert(battle.events[6].kind=="end")
callbacks.EnteredCombat(enemy,"fight3")
callbacks.EnteredCombat(host,"fight3")
callbacks.EnteredCombat(second,"fight3")
callbacks.UsingSpellOnTarget(host,enemy,"fire",nil,nil,727)
callbacks.CastSpell(host,"fire",nil,nil,727)
callbacks.AttackedBy(enemy,host,host,"Fire",5,"Spell",727)
callbacks.MissedBy(second,host,host,727)
callbacks.StatusApplied(enemy,"burn",host,727)
callbacks.StatusApplied(enemy,"HIDDEN",host,727)
callbacks.StatusApplied(enemy,"",host,727)
callbacks.AttackedBy(ally,enemy,second,"Slashing",4,"Attack",911)
callbacks.DownedChanged(ally,1)
callbacks.TemplateUseFinished(host,"template","item",1)
callbacks.DownedChanged(ally,0)
callbacks.Died(second)
callbacks.CastSpell("elsewhere","fire",nil,nil,727)
callbacks.AttackedBy(host,enemy,enemy,"Fire",0,"Spell",0)
callbacks.LeftCombat(second,"fight3")
callbacks.CastSpell(second,"fire",nil,nil,727)
nextSample()
local e=battle.events
assert(battle.version==2 and #e==15 and not battle.limited)
assert(e[4].label=="测试火焰" and e[4].kind=="aim" and e[5].kind=="cast")
for i=4,8 do assert(e[i].link==1) end
assert(e[6].a==5 and e[6].label=="Fire" and e[6].dst==e[4].dst)
assert(e[7].kind=="miss" and e[7].dst~=e[6].dst)
assert(e[8].label=="测试灼烧" and e[9].src==e[7].dst and e[9].owner==e[6].dst)
assert(e[9].link==2 and e[9].dst==2)
assert(e[10].kind=="down" and e[11].label=="测试药水" and not e[11].link)
assert(e[12].kind=="up" and e[13].kind=="death" and e[14].link==nil)
assert(#battle.actors==4 and battle.actors[3].label==battle.actors[4].label)
local function noIds(t)
    for k, v in pairs(t) do
        if type(v)=="table" then noIds(v)
        elseif type(v)=="string" then
            assert(not v:find(host,1,true) and not v:find(enemy,1,true))
        end
    end
end
noIds(battle)
callbacks.DownedChanged(ally,0)
callbacks.LeftCombat(enemy,"fight3")
callbacks.Died(enemy)
nextSample()
assert(battle.events[#battle.events-1].edge=="after" and battle.events[#battle.events].kind=="end")
callbacks.AttackedBy(enemy,host,host,"Fire",2,"Spell",1)
callbacks.EnteredCombat(host,"next")
nextSample()
assert(battle.events[2].edge=="before" and battle.events[2].a==2 and last.serial==battle.serial)
print("PASS observer simulation")
