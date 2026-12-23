/* An isolated SDL process. No game, user folders, live input or desktop IPC. */
#include "WalkGate.h"
#include "Stick.h"
#include <stdio.h>
#include <stdlib.h>
#include <wchar.h>

static int64_t mock_time;
static int key,focus,checks;
static int64_t milliseconds(void) {return mock_time;}
static int holding(void) {return key;}
static int in_front(void) {return focus;}
#define CHECK(e) do { checks++; if (!(e)) { \
    fprintf(stderr,"FAILED %s, line %d (%s)\n",#e,__LINE__,SDL_GetError()); exit(2); \
} } while (0)

static void test_parser(void) {
    const char *run="0123456789abcdef0123456789abcdef";
    char msg[200]={0};
    StickFrame f;
    const char *invalid[]={"","123 D 0 0","123 D 450 160","123 D 999 20","123 D -0 360",
        "123 D -300 0","123 D 390 0 ","123 D 390 0\n","123 D +370 0","123 D 370 00",
        "123 Z 1 2","123 X 440 0","123 A 390 0","123  D 390 0","123 D 450 -",
        "123 D - 470","123 D 390 0 0","-123 D 450 0","000123 D 0 -390",
        "1234567890123456 D 440 0","123 D 0 NaN","123 D -440 -200","123 K 400 0","123 K 1 0"};
    for (size_t i=0;i<sizeof(invalid)/sizeof(*invalid);i++) {
        int n=snprintf(msg,sizeof(msg),"CW1 %s %s!",run,invalid[i]);
        CHECK(!parse_stick(msg,n,run,&f));
    }
    int n=snprintf(msg,sizeof(msg),"CW1 %s 90008000 D -212 382!",run);
    CHECK(parse_stick(msg,n,run,&f));
    CHECK(f.x==-212 && f.y==382 && f.stamp==90008000);
    CHECK(!parse_stick(msg,n,"0123456789abcdef0123456789abcdee",&f));
    for (int i=0;i<n;i++) CHECK(!parse_stick(msg,i,run,&f));
    msg[n]='\0';
    CHECK(!parse_stick(msg,n+1,run,&f));
    n=snprintf(msg,sizeof(msg),"CW1 %s 90008009 Z 0 0!",run);
    CHECK(parse_stick(msg,n,run,&f) && f.kind=='Z');
    n=snprintf(msg,sizeof(msg),"CW1 %s 90008010 K 0 0!",run);
    CHECK(parse_stick(msg,n,run,&f) && f.kind=='K' && !f.x && !f.y);
}
static int tick(WalkGate *g,int time,int pressed) {
    StickFrame f={time,400,0,g->started?'D':'P'};
    WalkInput in={time,time,1,pressed,0,1,&f};
    return advance(g,&in);
}
static WalkGate start(void) {
    WalkGate g={0};
    CHECK(tick(&g,1000,1)==LOOKING);
    CHECK(tick(&g,1060,1)==LOOKING);
    CHECK(tick(&g,1120,1)==RELEASE_FIRST);
    CHECK(tick(&g,1180,0)==READY);
    CHECK(tick(&g,1240,1)==ARMING);
    CHECK(tick(&g,1330,1)==ARMING);
    CHECK(tick(&g,1420,1)==DRIVING);
    return g;
}
static void test_gate(void) {
    Uint8 keys[SDL_NUM_SCANCODES]={0};
    CHECK(!other_controls(keys,SDL_NUM_SCANCODES,0));
    keys[SDL_SCANCODE_F7]=1;
    CHECK(!other_controls(keys,SDL_NUM_SCANCODES,0));
    CHECK(other_controls(keys,SDL_NUM_SCANCODES,SDL_BUTTON_LMASK));
    CHECK(other_controls(NULL,SDL_NUM_SCANCODES,0));
    CHECK(other_controls(keys,SDL_NUM_SCANCODES-1,0));
    for (int i=0;i<SDL_NUM_SCANCODES;i++) {
        keys[i]=1;
        CHECK(other_controls(keys,SDL_NUM_SCANCODES,0)==(i!=SDL_SCANCODE_F7));
        if (i!=SDL_SCANCODE_F7) keys[i]=0;
    }
    WalkGate before={0};
    CHECK(tick(&before,1000,0)==LOOKING && tick(&before,1060,0)==LOOKING);
    CHECK(tick(&before,1120,0)==READY);
    StickFrame initial={1180,400,0,'P'};
    WalkInput busy={1180,1180,1,1,1,1,&initial};
    CHECK(advance(&before,&busy)==OVERRIDDEN && !before.held && !before.started);
    CHECK(tick(&before,1210,1)==OVERRIDDEN);
    WalkGate dry={.probe=1},regular={0};
    StickFrame probe={1000,0,0,'K'};
    WalkInput trial={1000,1000,0,1,0,1,&probe};
    CHECK(advance(&regular,&trial)==INVALID);
    for (int i=0;i<10;i++) {
        trial.now=trial.pulse=probe.stamp=1000+i*50;
        trial.focused=i>=6;
        CHECK(advance(&dry,&trial)==(i==9?INSPECTED:LOOKING));
        CHECK(!dry.held && !dry.started && !dry.current.x && !dry.current.y);
    }
    CHECK(tick(&dry,1500,1)==INSPECTED);
    dry=(WalkGate){.probe=1};
    CHECK(tick(&dry,1500,1)==INVALID && !dry.held);
    WalkGate sample=start();
    for (int i=0;i<14;i++) {
        WalkGate g=sample;
        StickFrame f={1480,0,390,'D'};
        WalkInput in={1480,1440,1,1,0,1,&f};
        int reason=STOPPED;
        switch (i) {
        case 0: in.key=0; break;
        case 1: in.interrupted=1; reason=OVERRIDDEN; break;
        case 2: in.focused=0; reason=LOST_FOCUS; break;
        case 3: in.device_ok=0; reason=LOST_PAD; break;
        case 4: in.pulse=1239; reason=NO_LEASE; break;
        case 5: in.now=1571; reason=DEADLINE; break;
        case 6: f.stamp=1419; reason=WRONG_CLOCK; break;
        case 7: f.stamp=1490; reason=WRONG_CLOCK; break;
        case 8: f.kind='X'; reason=NO_ROUTE; break;
        case 9: g.moved=1;f.kind='Z'; reason=LANDED; break;
        case 10: in.frame=NULL; in.now=1561; reason=NO_ROUTE; break;
        case 11: f.stamp=1420; f.kind='P'; reason=INVALID; break;
        case 12: in.now=1390; reason=WRONG_CLOCK; break;
        case 13: in.pulse=0; reason=NO_LEASE; break;
        }
        CHECK(advance(&g,&in)==reason && g.current.x==0 && g.current.y==0);
        CHECK(tick(&g,1620,1)==reason);
        CHECK(tick(&g,1680,0)==reason && tick(&g,1740,1)==reason);
    }
    WalkGate g=sample;
    for (int i=1;i<=40;i++) CHECK(tick(&g,1420+100*i,1)==DRIVING);
    CHECK(tick(&g,5421,1)==DEADLINE);
    g=sample;
    WalkInput in={1490,1450,1,1,0,1,NULL};
    CHECK(advance(&g,&in)==DRIVING && g.current.x==400);
    in.now=1561;in.pulse=1520;
    CHECK(advance(&g,&in)==NO_ROUTE);
    g=sample;
    for (int i=1;i<=6;i++) {
        StickFrame first={1420+i*100,0,395,'P'};
        WalkInput attempt={first.stamp,first.stamp,1,1,0,1,&first};
        CHECK(advance(&g,&attempt)==(i<6?DRIVING:STUCK));
    }
    for (int i=0;i<6;i++) {
        g=(WalkGate){0};
        const int outcome[]={UNEXPECTED_MOTION,NO_ROUTE,NO_CAMERA,UNSAFE_GROUND,DANGER,CHANGED};
        StickFrame f={2000,0,0,"DZCBHV"[i]};
        WalkInput attempt={2000,2000,1,1,0,1,&f};
        CHECK(advance(&g,&attempt)==outcome[i]);
    }
    g=(WalkGate){0};
    in.now=1000;
    for (int i=0;i<26;i++,in.now+=100) {
        in.pulse=in.now;
        CHECK(advance(&g,&in)==LOOKING);
    }
    in.pulse=in.now;
    CHECK(advance(&g,&in)==NO_CLIENT);
}
static void test_plugin(void) {
    /* Exercise the exact staged DLL in a non-game process. A rejected
     * host may not pin the module or set up a persistent device. */
    WCHAR path[1024];
    const WCHAR name[]=L"CampfireWalk.dll";
    DWORD n=GetModuleFileNameW(NULL,path,1024);
    CHECK(n>0 && n<1024);
    WCHAR *file=wcsrchr(path,L'\\');
    CHECK(file && file-path+1+sizeof(name)/sizeof(*name)<1024);
    memcpy(file+1,name,sizeof(name));
    HMODULE lab=LoadLibraryW(path);
    CHECK(lab!=NULL);
    FARPROC symbol=GetProcAddress(lab,"Init");
    CHECK(symbol!=NULL);
    void (__cdecl *initialize)(void);
    _Static_assert(sizeof(initialize)==sizeof(symbol),"function pointer width");
    memcpy(&initialize,&symbol,sizeof(symbol));
    initialize();initialize();
    CHECK(SDL_NumJoysticks()==0);
    CHECK(FreeLibrary(lab));
    CHECK(GetModuleHandleW(name)==NULL);
}
static void test_pad(void) {
    SDL_SetMainReady();
    SDL_SetHint(SDL_HINT_XINPUT_ENABLED,"0");
    SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI,"0");
    SDL_SetHint(SDL_HINT_JOYSTICK_RAWINPUT,"0");
    SDL_SetHint(SDL_HINT_DIRECTINPUT_ENABLED,"0");
    SDL_SetHint(SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS,"1");
    CHECK(SDL_Init(SDL_INIT_GAMECONTROLLER)==0);
    CHECK(SDL_NumJoysticks()==0);
    test_plugin();
    for (int stop=0;stop<5;stop++) {
        Stick s={.id=-1},other={.id=-1};
        focus=key=1;
        mock_time=1000;
        CHECK(attach(&s));
        CHECK(!attach(&other));
        CHECK(sole_device(&s));
        SDL_GameController *game=SDL_GameControllerOpen(0);
        CHECK(game!=NULL);
        CHECK(SDL_JoystickNumAxes(s.joystick)==2 && SDL_JoystickNumButtons(s.joystick)==0);
        CHECK(publish(&s,240,-320,1100));
        SDL_GameControllerUpdate();
        CHECK(s.frames>0);
        CHECK(SDL_GameControllerGetAxis(game,SDL_CONTROLLER_AXIS_LEFTX)==240*32767/1000);
        CHECK(SDL_GameControllerGetAxis(game,SDL_CONTROLLER_AXIS_LEFTY)==-320*32767/1000);
        for (int a=SDL_CONTROLLER_AXIS_RIGHTX;a<SDL_CONTROLLER_AXIS_MAX;a++)
            CHECK(!SDL_GameControllerGetAxis(game,(SDL_GameControllerAxis)a));
        int foreign=-1;
        if (stop==0) key=0;
        if (stop==1) focus=0;
        if (stop==2) mock_time=1101;
        if (stop==3) foreign=SDL_JoystickAttachVirtual(SDL_JOYSTICK_TYPE_GAMECONTROLLER,2,0,0);
        if (stop==4) s.invalid=1;
        SDL_GameControllerUpdate();
        CHECK(!SDL_GameControllerGetAxis(game,SDL_CONTROLLER_AXIS_LEFTX));
        CHECK(!SDL_GameControllerGetAxis(game,SDL_CONTROLLER_AXIS_LEFTY));
        CHECK(s.invalid && !publish(&s,400,0,1200));
        SDL_GameControllerClose(game);
        detach(&s);
        if (foreign>=0) {
            CHECK(SDL_NumJoysticks()==1 && SDL_JoystickIsVirtual(0));
            CHECK(SDL_JoystickDetachVirtual(0)==0);
        }
        CHECK(SDL_NumJoysticks()==0);
    }
    /* A real application can keep its controller handle after we detach
     * our joystick. Neither that handle nor a later attachment may retain
     * the previous input, even when the device index is reused. */
    Stick first={.id=-1},second={.id=-1};
    focus=key=1;mock_time=2000;
    CHECK(attach(&first));
    SDL_GameController *held=SDL_GameControllerOpen(0);
    CHECK(held && publish(&first,390,0,2100));
    SDL_GameControllerUpdate();
    CHECK(SDL_GameControllerGetAxis(held,SDL_CONTROLLER_AXIS_LEFTX)>0);
    SDL_JoystickID prior=first.id;
    CHECK(publish(&first,0,0,0));
    SDL_GameControllerUpdate();
    CHECK(!SDL_GameControllerGetAxis(held,SDL_CONTROLLER_AXIS_LEFTX));
    detach(&first);
    SDL_GameControllerUpdate();
    CHECK(!SDL_GameControllerGetAttached(held) && SDL_NumJoysticks()==0);
    CHECK(attach(&second) && second.id!=prior);
    SDL_GameController *next=SDL_GameControllerOpen(0);
    CHECK(next && publish(&second,0,390,2100));
    SDL_GameControllerUpdate();
    CHECK(!SDL_GameControllerGetAxis(next,SDL_CONTROLLER_AXIS_LEFTX));
    CHECK(SDL_GameControllerGetAxis(next,SDL_CONTROLLER_AXIS_LEFTY)>0);
    CHECK(!SDL_GameControllerGetAxis(held,SDL_CONTROLLER_AXIS_LEFTX) && !SDL_GameControllerGetAxis(held,SDL_CONTROLLER_AXIS_LEFTY));
    SDL_GameControllerClose(held);
    CHECK(sole_device(&second));
    detach(&second);
    CHECK(!SDL_GameControllerGetAttached(next) && SDL_NumJoysticks()==0);
    SDL_GameControllerClose(next);
    SDL_Quit();
}
int main(void) {
    test_parser();
    test_gate();
    test_pad();
    printf("PASS %d checks, isolated SDL %d.%d.%d, two axes and no buttons\n",
        checks,SDL_MAJOR_VERSION,SDL_MINOR_VERSION,SDL_PATCHLEVEL);
    return 0;
}
