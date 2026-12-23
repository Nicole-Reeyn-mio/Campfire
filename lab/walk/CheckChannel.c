/* The real SDL device and unmodified gate under a synthetic BG3 world.
 * Only the test scope is accessible. No regular mapping or input events. */
#define CAMPFIRE_OFFLINE
#include "Walk.c"
#include <lua.h>
#include <lauxlib.h>
#include <lualib.h>
#include <stdio.h>
#include <stdlib.h>
#define REQUIRE(x) do {if (!(x)) {fprintf(stderr,"loop stopped at %d: %s\n",__LINE__,#x);exit(2);}} while(0)
static int replace(lua_State *L) {
    const char *a=luaL_checkstring(L,1),*b=luaL_checkstring(L,2);
    for (int i=0;i<10;i++) {
        if (MoveFileExA(a,b,MOVEFILE_REPLACE_EXISTING)) return 0;
        Sleep(1);
    }
    return luaL_error(L,"fixture busy");
}
static void checked(lua_State *L,int status) {
    if (status!=LUA_OK) {fprintf(stderr,"Lua loop: %s\n",lua_tostring(L,-1));exit(2);}
}
static void button(int held) {
    SDL_Event e={0};
    e.type=held?SDL_KEYDOWN:SDL_KEYUP;
    e.key.keysym.scancode=SDL_SCANCODE_F7;
    on_event(NULL,&e); /* direct call on the test object, never dispatch */
}
static int64_t absolute(int64_t x) { return x<0?-x:x; }

int main(int argc,char **argv) {
    REQUIRE(argc==2);
    const char *token=getenv("CAMPFIRE_TEST_CHANNEL");
    const char *scene=getenv("CAMPFIRE_TEST_WALK");
    REQUIRE(scene && token && strlen(token)==32 && strspn(token,"0123456789abcdef")==32);
    WCHAR scope[33]={0};
    for (int i=0;i<32;i++) scope[i]=(WCHAR)token[i];
    swprintf(map_name,128,L"Local\\Campfire.Test.Walk.%ls",scope);
    swprintf(frame_path,1024,L"artifacts\\tests\\link-%ls\\stride.txt",scope);
    REQUIRE(QueryPerformanceFrequency(&frequency));
    SDL_SetMainReady();
    SDL_SetHint(SDL_HINT_XINPUT_ENABLED,"0");
    SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI,"0");
    SDL_SetHint(SDL_HINT_JOYSTICK_RAWINPUT,"0");
    SDL_SetHint(SDL_HINT_DIRECTINPUT_ENABLED,"0");
    SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS,"1");
    REQUIRE(SDL_Init(SDL_INIT_GAMECONTROLLER)==0 && SDL_NumJoysticks()==0);
    lua_State *L=luaL_newstate();
    REQUIRE(L);
    luaL_openlibs(L);
    lua_pushcfunction(L,replace);lua_setglobal(L,"replace");
    checked(L,luaL_loadfile(L,"tests/WalkLoop.lua"));
    lua_pushstring(L,token);lua_pushstring(L,scene);
    if (strcmp(argv[1],"source")) lua_pushstring(L,argv[1]);else lua_pushnil(L);
    checked(L,lua_pcall(L,3,1,0));
    REQUIRE(lua_isfunction(L,1));
    int success=!strcmp(scene,"straight")||!strcmp(scene,"side")||!strcmp(scene,"bend")||!strcmp(scene,"rotated");
    int inspecting=!strcmp(scene,"inspect") || !strcmp(scene,"badcamera") || !strcmp(scene,"inspectpad");
    int otherpad=!strcmp(scene,"otherpad") || !strcmp(scene,"inspectpad");
    int preheld=!strcmp(scene,"preheld");
    int early=!strcmp(scene,"early");
    int prekey=!strcmp(scene,"prekey"),preclick=!strcmp(scene,"preclick");
    int prevented=prekey || preclick || otherpad || preheld || early || inspecting;
    int foreign=-1,waiting=0;
    if (otherpad) {
        foreign=SDL_JoystickAttachVirtual(SDL_JOYSTICK_TYPE_GAMECONTROLLER,2,0,0);
        REQUIRE(foreign==0);
    }
    Shared *m=NULL;
    Session s={0};
    SDL_GameController *device=NULL;
    int pressed=0,arrived=0,polled=0,acted=0,neutral=0;
    double px=0.0,pz=0.0;
    int64_t born=milliseconds(),finished=0,onset=0;
    int x=0,y=0;
    int64_t last_point=-100;
    FILE *trace=NULL;
    if (getenv("CAMPFIRE_WALK_RECORD")) {
        char path[160];
        snprintf(path,sizeof(path),"artifacts/tests/link-%s/synthetic.trace",token);
        trace=fopen(path,"wb");
        REQUIRE(trace);
    }
    while (milliseconds()-born<24000) {
        int64_t t=milliseconds();
        lua_pushvalue(L,1);
        lua_pushinteger(L,t);lua_pushinteger(L,x);lua_pushinteger(L,y);
        checked(L,lua_pcall(L,3,4,0));
        arrived=lua_toboolean(L,-4);
        px=lua_tonumber(L,-3);pz=lua_tonumber(L,-2);
        polled=(int)lua_tointeger(L,-1);
        lua_settop(L,1);
        if (!m) {
            HANDLE h=OpenFileMappingW(FILE_MAP_READ|FILE_MAP_WRITE,FALSE,map_name);
            if (h) {
                m=(Shared *)MapViewOfFile(h,FILE_MAP_READ|FILE_MAP_WRITE,0,0,sizeof(Shared));
                CloseHandle(h);REQUIRE(m!=NULL);
                if (!begin_session(&s,m)) {UnmapViewOfFile(m);m=NULL;}
            }
        }
        if (m) {
            if (inspecting) {
                REQUIRE(s.gate.probe && !s.listening && !device && !s.gate.held && !s.gate.started);
                /* Even a down bit in this process cannot authorize this mode. */
                down=1;
            }
            if (!pressed && (s.gate.phase==READY || preheld)) {
                if (prekey) fake_keys[SDL_SCANCODE_W]=1;
                if (preclick) fake_buttons=SDL_BUTTON_RMASK;
                button(1);pressed=1;
            }
            if (preheld && s.gate.phase==RELEASE_FIRST) waiting++;
            if (early && s.gate.phase==ARMING) button(0);
            if (onset && t-onset>195) {
                if (!strcmp(scene,"release")) button(0);
                if (!strcmp(scene,"focus")) fake_focus=0;
                if (!strcmp(scene,"override")) {
                    SDL_Event e={0};e.type=SDL_MOUSEBUTTONDOWN;on_event(NULL,&e);
                }
            }
            if (!finished) step_session(&s,m);
            if (s.stick.joystick && !device) {
                device=SDL_GameControllerOpen(0);
                REQUIRE(device!=NULL);
            }
            SDL_GameControllerUpdate();
            x=device?SDL_GameControllerGetAxis(device,SDL_CONTROLLER_AXIS_LEFTX):0;
            y=device?SDL_GameControllerGetAxis(device,SDL_CONTROLLER_AXIS_LEFTY):0;
            if (prevented) {
                REQUIRE(!x && !y && !s.gate.started && !s.stick.frames);
                if (!early) REQUIRE(!device && !s.stick.joystick);
            }
            if (x || y) {
                REQUIRE(pressed && !finished && s.gate.phase==DRIVING && !neutral);
                REQUIRE(absolute(x)<15500 && absolute(y)<15500);
                if (!onset) onset=t;
                acted++;
            }
            if (trace && onset && !finished && (t-last_point>=36 || terminal(s.gate.phase))) {
                fprintf(trace,"%lld %d %d %d %d %d\n",(long long)(t-onset),
                    (int)(-px*1000+0.5),(int)(pz*1000+(pz>=0?0.5:-0.5)),x,y,s.gate.phase);
                last_point=t;
            }
            if (terminal(s.gate.phase)) {
                if (!finished) finished=t;
                REQUIRE(x==0 && y==0);
                neutral++;
                if ((!success || arrived) && neutral>=12) break;
                if (t-finished>4000) break;
            }
        }
        Sleep(10);
    }
    printf("mock %s phase=%d moving=%d neutral=%d polls=%d end=(%.2f,%.2f) arrived=%d\n",
        scene,s.gate.phase,acted,neutral,polled,px,pz,arrived);
    REQUIRE(m && neutral>=10 && polled>=6);
    if (prevented) {
        REQUIRE(!acted && !onset && px==0 && pz==0 && !arrived);
        if (otherpad) REQUIRE(!pressed && s.gate.phase==BUSY_PAD && SDL_NumJoysticks()==1);
        if (inspecting) {
            REQUIRE(!pressed && !device && !s.listening);
            if (!otherpad) REQUIRE(s.gate.phase==(!strcmp(scene,"inspect")?INSPECTED:NO_CAMERA));
        }
        if (preheld) REQUIRE(pressed && waiting>10 && s.gate.phase==NO_ROUTE);
        if (early) REQUIRE(pressed && device && s.gate.phase==STOPPED);
        if (prekey || preclick) REQUIRE(pressed && s.gate.phase==OVERRIDDEN);
    } else REQUIRE(pressed && acted>=2);
    REQUIRE(success==arrived && (s.gate.phase==LANDED)==success);
    if (success) {
        REQUIRE(px< -1.25);
        if (!strcmp(scene,"side")) REQUIRE(pz< -0.7);
    } else {
        REQUIRE(px> -1.4);
        if (!strcmp(scene,"release")) REQUIRE(s.gate.phase==STOPPED);
        if (!strcmp(scene,"stuck")) REQUIRE(s.gate.phase==STUCK && finished-onset<=630);
        if (!strcmp(scene,"obstacle") || !strcmp(scene,"crossing")) REQUIRE(s.gate.phase==UNSAFE_GROUND);
        if (!strcmp(scene,"drift")) REQUIRE(s.gate.phase==NO_CAMERA);
        if (!strcmp(scene,"hostile")) REQUIRE(s.gate.phase==DANGER);
        if (!strcmp(scene,"combat")) REQUIRE(s.gate.phase==CHANGED);
        if (!strcmp(scene,"switch")) REQUIRE(s.gate.phase==NO_CAMERA);
        if (!strcmp(scene,"lost")) REQUIRE(s.gate.phase==NO_ROUTE);
        if (!strcmp(scene,"focus")) REQUIRE(s.gate.phase==LOST_FOCUS);
        if (!strcmp(scene,"override")) REQUIRE(s.gate.phase==OVERRIDDEN);
        if (!strcmp(scene,"freeze") || !strcmp(scene,"cancel")) REQUIRE(s.gate.phase==NO_LEASE);
    }
    if (trace) REQUIRE(fclose(trace)==0);
    if (device) SDL_GameControllerClose(device);
    end_session(&s);UnmapViewOfFile(m);
    if (otherpad) REQUIRE(SDL_JoystickIsVirtual(foreign) && SDL_JoystickDetachVirtual(foreign)==0);
    REQUIRE(SDL_NumJoysticks()==0);
    lua_close(L);SDL_Quit();
    return 0;
}
