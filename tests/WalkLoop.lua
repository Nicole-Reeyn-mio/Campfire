-- Called by the isolated SDL loop with measured axes, not planned movement.
-- Both files and the memory mapping are under a test-only scope.
local scope,scene,bundle=...
assert(scope:match("^[a-f0-9]+$") and #scope==32)
local folder="artifacts/tests/link-"..scope.."/"
local q=assert(loadfile("tests/WalkLab.lua"))("fixture")(bundle)
local function write(name,data)
    local tmp=folder.."tmp-"..name
    local f=assert(io.open(tmp,"wb"));assert(f:write(data));f:close()
    -- The test host provides the replace operation for the three fixtures.
    replace(tmp,folder..name)
end
local function read()
    local f=io.open(folder.."read-sight.txt","rb")
    if f then local data=f:read(225);f:close();return data end
end
local function setup()
    local inspect=scene=="inspect" or scene=="badcamera" or scene=="inspectpad"
    q.emit=function(data)
        if inspect then assert(data:match(" [KXCV] 0 0!$"),"diagnostic must have no direction") end
        write("stride.txt",data)
    end
    if scene=="badcamera" then q.game.FollowTarget=q.hero end
    if scene=="bend" then
        q.paths.find=function(p)
            table.insert(p.Nodes,2,{Position={-1,1,0.36}})
            return true
        end
    elseif scene=="side" then
        q.paths.tile=function(tile,p)
            if p[1]<-1.15 and math.abs(p[3])<0.15 then tile.Flags.Blocker=true end
            return tile
        end
    elseif scene=="rotated" then
        q.inv[1],q.inv[3],q.inv[5],q.inv[7]=0,1,0.8,0
    end
end
setup()
local before,sample,nextPoll=0,0,0
local polled,arrived,observed=0,false,false
return function(now,x,y)
    local raw=read()
    local dt=before==0 and 0 or now-before
    before=now
    q.time(now,os.time())
    q.permission(raw)
    if scene~="stuck" then q.walk(dt,x/32767,y/32767) end
    if q.actor.x< -0.28 then
        if scene=="combat" then q.actor.fighting=true end
        if scene=="crossing" then q.sim.world[q.sim.guest].x=-0.8 end
        if scene=="drift" then
            local angle=math.rad(math.min(12,(q.turn or 0)+dt*0.04))
            q.turn=math.deg(angle)
            q.inv[1],q.inv[3],q.inv[5],q.inv[7]=math.cos(angle),math.sin(angle),0.8*math.sin(angle),-0.8*math.cos(angle)
        end
        if scene=="obstacle" then
            q.paths.tile=function(t,p) if p[1]<-0.9 then t.Flags.Door=true end;return t end
        end
        if scene=="switch" then q.game.FollowTarget=q.hero end
        if scene=="lost" then q.lost=true end
        if scene=="hostile" then q.unsafe=true end
    end
    if now>=sample then
        sample=now+47
        q.tick()
    end
    if now>=nextPoll then
        nextPoll=now+900
        local state,receipt=q.poll(raw)
        write("state.json",q.sim.json(state))
        if receipt then
            polled=polled+1
            local evidence=receipt.evidence
            if scene=="inspect" or scene=="badcamera" or scene=="inspectpad" then
                assert(raw:sub(-2)~=":3" and (receipt.mode~="j" or raw:sub(-2)==":4"))
            end
            if raw:sub(-2)==":3" then
                assert(receipt.mode=="j")
                observed=true
            end
            if evidence and evidence.phase=="arrived" then
                assert(observed and evidence.step and evidence.step.checks>5 and evidence.left<=35)
                arrived=true
            end
            local data=q.sim.json(receipt)
            assert(not data:find("8888%-4888") and not data:find("points") and not data:find("position"))
            write("sight.json",data)
        end
    end
    assert(q.hero.x==7 and q.hero.z==0 and q.actor.x<=0.05 and q.actor.x>=-2.4)
    assert(q.paths.paths==q.paths.freed and q.paths.violations==0)
    return arrived,q.actor.x,q.actor.z,polled
end
