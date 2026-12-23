-- Run client-side rendering entirely against a controlled widget stub.
local clock,stamp=1000,1760000000
local host,playing=true,true
local token=string.rep("a",32)
local prefix=table.concat({stamp,string.rep("b",32),"1000-1",0,string.rep("d",32)},":")
local function make(mode) return table.concat({prefix,mode,string.rep("e",24),string.rep("f",24),token},":") end
local raw,packet
local listener,scheduled,queued,widget,reads,draws,denials=nil,{},nil,nil,0,0,0
local pick={Activated=true,Inner={WorldPosition={5,1,4}}}
local function disallow(_,k) denials=denials+1;error("forbidden "..k) end
local function window()
    draws=draws+1
    local w={rows={}}
    function w:SetBgAlpha() end
    function w:SetColor() end
    function w:SetPos(where,how,pivot) self.pos=where;assert(how=="Always" and pivot[1]==0.5) end
    function w:AddText(line)
        local text={Label=line,SetColor=function(self,k,rgb) self.color=rgb end}
        self.rows[#self.rows+1]=text;return text
    end
    function w:Destroy() self.gone=true end
    widget=w
    return w
end
local function send(row,other)
    packet=row
    listener({Channel=other or "Campfire.Guide.1",Payload="encoded"})
end
local function render()
    local fn=queued;queued=nil
    if fn then fn() end
end
local function advance(ms)
    clock=clock+ms
    local timers=scheduled;scheduled={}
    for _,fn in ipairs(timers) do fn() end
    render()
end
local function payload()
    return {run=token,version=1,slot=2,session="1000-1",serial=0,stamp=stamp,goal={6,1,4},left=186,toward=true}
end
local client={
    Utils={GetGameState=function() return playing and "Running" or "LoadSession" end},
    ClientNet=setmetatable({IsHost=function() return host end},{__index=disallow}),
    Timer={ClockEpoch=function() return stamp end,MonotonicTime=function() return clock end,
        WaitForRealtime=function(ms,fn) assert(ms==120);scheduled[#scheduled+1]=fn end},
    Json={Parse=function(body) assert(body=="encoded");return packet end},
    Events={NetMessage={Subscribe=function(_,fn) listener=fn end}},
    IMGUI={NewWindow=window,GetViewportSize=function() return {1920,1080} end},
    IO=setmetatable({LoadFile=function(path)
        reads=reads+1;assert(path=="Campfire/read-sight.txt");return raw
    end},{__index=disallow}),
    UI={GetPickingHelper=function(i) assert(not queued);if i==0 then return pick end end,
        Defer=function(fn) assert(not queued);queued=fn end},
    Input=setmetatable({},{__index=disallow})
}
-- The replay also loads the real client bootstrap in a separate Lua
-- environment, as the server has different globals and no mouse widget.
local folder="mod/Mods/CampfireObserver/ScriptExtender/Lua/"
local env=setmetatable({Ext=client},{__index=_G})
local function read(name) return assert(loadfile(folder..name,"t",env))() end
if ...=="fixture" then
    local loading,loaded
    client.Events.SessionLoading={Subscribe=function(_,fn) loading=fn end}
    client.Events.SessionLoaded={Subscribe=function(_,fn) loaded=fn end}
    client.Require=function(name) assert(name=="TrailHint.lua");return read(name) end
    local wait=client.Timer.WaitForRealtime
    client.Timer.WaitForRealtime=function(ms,fn) if ms~=1000 then wait(ms,fn) end end
    local load=client.IO.LoadFile
    client.IO.LoadFile=function(path) if path~="Campfire/read-log.txt" then return load(path) end end
    read("BootstrapClient.lua")
    loading();loaded()
    assert(listener and not widget and reads==0)
    return function(message,marker,at)
        raw,stamp=marker,at
        if not message then
            advance(320)
            assert(widget and not widget.Visible and denials==0)
            loading();advance(120);assert(widget.gone and #scheduled==0)
            return
        end
        pick.Inner.WorldPosition={2.1,1,0}
        send(message);advance(120)
        assert(widget and widget.Visible and widget.NoInputs and widget.NoFocusOnAppearing)
        assert(widget.rows[1].Label:find("#3",1,true) and widget.rows[1].Label:find("IN",1,true)
            and widget.rows[1].Label:find(string.format("%.1f m",message.left/100),1,true))
        assert(widget.rows[2].Label:find("[near]",1,true) and denials==0)
    end
end
local hint=read("TrailHint.lua")
assert(listener and draws==0 and reads==0 and #scheduled==0)
send(payload(),"different")
host=false;send(payload());host=true
playing=false;send(payload());playing=true
for _,change in ipairs({
    function(t) t.stamp=stamp-2 end,function(t) t.stamp=stamp+1 end,function(t) t.left=-1 end,
    function(t) t.left=1.2 end,function(t) t.run="abc" end,function(t) t.goal[2]=0/0 end,
    function(t) t.toward="1" end,function(t) t.version=2 end,function(t) t.slot=0 end
}) do
    local t=payload();change(t);send(t)
end
assert(not queued and #scheduled==0 and draws==0)
raw=make("p");send(payload());render();assert(draws==0)
raw=make("j");advance(120);assert(draws==0)
raw=make("h"):gsub("1000%-1","1000-2");advance(120);assert(draws==0)
raw=make("h");advance(120)
assert(widget.Visible and widget.NoInputs and widget.NoFocusOnAppearing and widget.NoSavedSettings and widget.NoNav
    and widget.NoDecoration and widget.pos[1]==960 and #widget.rows==2)
assert(widget.rows[1].Label:find("#2") and widget.rows[1].Label:find("IN") and widget.rows[1].Label:find("1.9 m",1,true))
assert(widget.rows[2].Label:find("1.0 m",1,true))
pick.Inner.WorldPosition={6,1.1,4.1};advance(120)
assert(widget.rows[2].Label:find("[near]",1,true))
pick.Selection={};advance(120);assert(widget.rows[2].Label=="Aim   --");pick.Selection=nil
pick.Inner.WorldPosition={6,4,4};advance(120);assert(widget.rows[2].Label=="Aim   --")
pick.Inner.WorldPosition={6,1,4}
raw=nil;advance(120);assert(widget.Visible)
advance(120);assert(not widget.Visible)
raw=make("h");advance(120);assert(widget.Visible)
raw=make("p");advance(120);assert(not widget.Visible)
raw=nil;advance(120);assert(not widget.Visible)
raw=make("q");advance(120);assert(widget.Visible and draws==1)
local nextFrame=payload();nextFrame.left=80;nextFrame.toward=false;send(nextFrame);advance(120)
assert(#scheduled==1 and widget.rows[1].Label:find("OUT") and widget.rows[1].Label:find("0.8 m",1,true))
advance(1850);assert(widget.gone and not widget.Visible and #scheduled==0)
send(payload());assert(queued);hint.Reset();render();advance(120)
assert(draws==1 and not widget.Visible)
send(payload());render();assert(draws==2 and widget.Visible)
host=false;advance(120);assert(widget.gone and not widget.Visible);host=true
send(payload());render();playing=false;advance(120)
assert(widget.gone and not widget.Visible and #scheduled==0 and denials==0)
print("PASS optional hint simulation")
