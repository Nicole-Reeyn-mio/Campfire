-- Optional in-game display. No keyboard, mouse events, game commands, files
-- written or messages returned. The cursor hit never leaves the local client.
local M={}
local net=Ext.ClientNet or Ext.Net
local ui=Ext.IMGUI
local generation,current,window,caption,readout=0,nil,nil,nil,nil
local confirmed
local function finite(n) return type(n)=="number" and n>=-100000 and n<=100000 end
local function whole(n,low,high) return type(n)=="number" and n>=low and n<=high and math.floor(n)==n end
local function hide()
    if window then pcall(function() window.Visible=false end) end
end
function M.Reset()
    generation=generation+1
    current=nil;confirmed=nil
    hide()
    if window then pcall(function() window:Destroy() end) end
    window,caption,readout=nil,nil,nil
end

local function running()
    local state=Ext.Utils.GetGameState()
    return net.IsHost()==true and (state=="Running" or state==18)
end
local function permitted(msg)
    local raw=Ext.IO.LoadFile("Campfire/read-sight.txt")
    if not raw or raw=="" then
        -- The desktop removes its own ticket between consecutive samples.
        -- Bridge just this gap for an already authorized run.
        local dt=confirmed and Ext.Timer.MonotonicTime()-confirmed
        return dt and dt>=0 and dt<=200
    end
    confirmed=nil
    if #raw>224 then return false end
    if raw:sub(-2)==":2" then raw=raw:sub(1,-3) end
    local stamp,ticket,session,serial,scope,a,b,run=raw:match(
        "^(%d+):(%x+):(%d+%-%d+):(%d+):(%x+):[hq]:(%x+):(%x+):(%x+)$")
    if not stamp or #stamp>11 or #ticket~=32 or #scope~=32 or #a~=24 or #b~=24 or a==b
        or run~=msg.run or session~=msg.session or tonumber(serial)~=msg.serial then return false end
    local age=Ext.Timer.ClockEpoch()-tonumber(stamp)
    if age<0 or age>2 then return false end
    confirmed=Ext.Timer.MonotonicTime()
    return true
end

local function aimDistance(goal)
    local picker=Ext.UI.GetPickingHelper(1)
    if not picker or not picker.Activated then picker=Ext.UI.GetPickingHelper(0) end
    if not picker or not picker.Activated or picker.Selection or picker.TargetOverride or not picker.Inner then return end
    local hit=picker.Inner.WorldPosition
    if not hit or not finite(hit[1]) or not finite(hit[2]) or not finite(hit[3]) then return end
    if hit[1]==0 and hit[2]==0 and hit[3]==0 then return end
    if math.abs(hit[2]-goal[2])>0.6 then return end
    local d=math.sqrt((hit[1]-goal[1])^2+(hit[2]-goal[2])^2+(hit[3]-goal[3])^2)
    if d<=9 then return d end
end

local function draw(msg)
    if not window then
        window=ui.NewWindow("Campfire###CampfireLocalGuide")
        window.Visible=false
        window.NoSavedSettings=true
        window.NoInputs=true
        window.NoNav=true
        window.NoFocusOnAppearing=true
        window.NoBringToFrontOnFocus=true
        window.NoDecoration=true
        window.NoMove=true
        window.AlwaysAutoResize=true
        window.Closeable=false
        window:SetBgAlpha(0.88)
        window:SetColor("WindowBg",{0.06,0.13,0.14,1})
        caption=window:AddText("")
        readout=window:AddText("")
        caption:SetColor("Text",{0.99,0.82,0.54,1})
    end
    local size=ui.GetViewportSize()
    if not size or not finite(size[1]) or not finite(size[2]) or size[1]<360 or size[2]<240 then hide();return end
    window:SetPos({size[1]*0.5,math.max(32,size[2]*0.12)},"Always",{0.5,0})
    caption.Label=string.format("CAMPFIRE   #%d    %s    %.1f m",msg.slot,msg.toward and "IN" or "OUT",msg.left/100)
    local ok,d=pcall(aimDistance,msg.goal)
    if not ok then d=nil end
    readout.Label=d and string.format("Aim   %.1f m   %s",d,d<=0.4 and "[near]" or "") or "Aim   --"
    readout:SetColor("Text",d and d<=0.4 and {0.50,0.93,0.75,1} or {0.94,0.94,0.91,1})
    window.Visible=true
end
local function alive(msg)
    local age=Ext.Timer.MonotonicTime()-msg.at
    return age>=0 and age<=1800 and running()
end
local function render(msg)
    if not alive(msg) then M.Reset();return end
    if permitted(msg) then
        draw(msg)
    else
        -- A packet without local confirmation cannot start its own watch.
        hide()
    end
end
local function update(token)
    if token~=generation or not current then return end
    if not alive(current) then M.Reset();return end
    local msg=current
    if not msg.queued then
        msg.queued=true
        Ext.UI.Defer(function()
            if token~=generation or msg~=current then return end
            msg.queued=false
            if not pcall(render,msg) then M.Reset() end
        end)
    end
    if token==generation then
        Ext.Timer.WaitForRealtime(120,function() if not pcall(update,token) then M.Reset() end end)
    end
end
local function receive(raw)
    if type(raw)~="string" or #raw>512 or not running() then return end
    local msg=Ext.Json.Parse(raw)
    if type(msg)~="table" or msg.version~=1 or type(msg.toward)~="boolean" or not whole(msg.slot,1,9999)
        or type(msg.run)~="string" or #msg.run~=32 or not msg.run:match("^[a-f0-9]+$")
        or not whole(msg.stamp,1,99999999999) or not whole(msg.left,0,350)
        or type(msg.session)~="string" or #msg.session>42 or not msg.session:match("^%d+%-%d+$")
        or not whole(msg.serial,0,2147483647) or type(msg.goal)~="table" or #msg.goal~=3 then return end
    for i=1,3 do if not finite(msg.goal[i]) then return end end
    local age=Ext.Timer.ClockEpoch()-msg.stamp
    if age<0 or age>1 then return end
    msg.at=Ext.Timer.MonotonicTime()
    msg.queued=false
    if current and (msg.run~=current.run or msg.session~=current.session or msg.serial~=current.serial) then M.Reset() end
    local start=current==nil
    current=msg
    if start then update(generation) end
end
if ui and net and type(net.IsHost)=="function" and Ext.Events.NetMessage then
    Ext.Events.NetMessage:Subscribe(function(e)
        if e.Channel=="Campfire.Guide.1" and not pcall(receive,e.Payload) then M.Reset() end
    end)
end
return M
