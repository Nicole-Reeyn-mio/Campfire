-- No game process. A synthetic Noesis tree, clock and request/reply channel.
local request, response, nextTick, pending, loading, loaded
local epoch, inUI, count = 1770000000, false, 0
local first = string.rep("a",32)
local second = string.rep("b",32)
local entries = {
    {CtxTransText={Text="<b>[1]</b> 造成 [2] 点伤害",Params={{Text="测试角色"},{Text="7"}}}},
    {CtxTransText={Text="成功率 [1]",Params={{Text="65%"}}}},
    {CtxTransText={Text="无参数"}},
    {}
}
local log={Name="CombatLog",DataContext={Data={CombatLog={Entries=entries}}}}
local root={Name="root",ChildrenCount=2,Child=function(_,i)
    assert(inUI)
    if i==1 then return {Name="OtherPanel"} end
    return log
end}
Ext={
    Events={
        SessionLoading={Subscribe=function(_,f) loading=f end},
        SessionLoaded={Subscribe=function(_,f) loaded=f end}
    },
    Timer={
        ClockEpoch=function() return epoch end,
        WaitForRealtime=function(ms,f) assert(ms==1000); nextTick=f end
    },
    IO={
        LoadFile=function(path) assert(path=="Campfire/read-log.txt"); return request end,
        SaveFile=function(path,data)
            assert(path=="Campfire/game-log.json")
            count=count+1
            response=data
        end
    },
    UI={
        Defer=function(f) assert(not pending); pending=f end,
        GetRoot=function() assert(inUI); return root end
    },
    Json={Stringify=function(x) return x end}
}
local function runUI()
    assert(pending)
    inUI=true
    pending()
    inUI=false
    pending=nil
end
dofile("mod/Mods/CampfireObserver/ScriptExtender/Lua/BootstrapClient.lua")
loaded()
assert(not pending)
for _,raw in ipairs({"malformed", (epoch-9)..":"..first, (epoch+1)..":"..first, epoch..":bad"}) do
    request=raw
    nextTick()
    assert(not pending)
end
request=epoch..":"..first
nextTick()
assert(not response)
runUI()
assert(response.status=="ok" and response.ticket==first and response.skipped==1)
assert(response.lines[1]=="测试角色 造成 7 点伤害" and response.lines[2]=="成功率 65%")
assert(response.lines[3]=="无参数")
nextTick()
assert(count==1 and not pending)
request=epoch..":"..second
nextTick()
loading()
runUI()
assert(count==1)
epoch=epoch+1
request=epoch..":"..first
loaded()
root.Find=function() return log end
for i=1,125 do entries[i]={CtxTransText={Text="row "..i}} end
runUI()
assert(response.clipped and #response.lines==120 and response.lines[1]=="row 6")
epoch=epoch+1
request=epoch..":"..first
root=nil
nextTick()
runUI()
assert(response.status=="missing" and not response.lines)
root=log
log.DataContext.Data.CombatLog.Entries={}
request=epoch..":"..second
nextTick()
runUI()
assert(response.status=="empty" and not response.lines)
print("PASS client log simulation")
