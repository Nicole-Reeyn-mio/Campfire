/* Optional Windows x64 NativeMods plugin. Only the documented Init export
 * starts it. No loader, process hook, keyboard synthesis or memory patch. */
#include "WalkGate.h"
#include "Stick.h"
#include <wchar.h>
#include <limits.h>

#define WALK_MAGIC 0x31574643
#define PROBE_MAGIC 0x31504643
typedef struct {
    volatile LONG magic;
    DWORD owner;
    volatile LONG64 pulse;
    char run[32];
    volatile LONG native_pid,phase;
    volatile LONG64 beat;
    volatile LONG applied;
    LONG reserved;
} Shared;
_Static_assert(sizeof(Shared)==72 && offsetof(Shared,pulse)==8 &&
    offsetof(Shared,run)==16 && offsetof(Shared,native_pid)==48 &&
    offsetof(Shared,phase)==52 && offsetof(Shared,beat)==56 &&
    offsetof(Shared,applied)==64,"Desktop wire layout");

static volatile LONG down,interrupted;
static LARGE_INTEGER frequency;
static Shared *lease;
static WCHAR frame_path[1024];
#ifdef CAMPFIRE_OFFLINE
static WCHAR map_name[128];
static LONG fake_focus=1;
static Uint8 fake_keys[SDL_NUM_SCANCODES];
static Uint32 fake_buttons;
#else
static const WCHAR map_name[]=L"Local\\Campfire.Walk.1";
#endif
static int64_t milliseconds(void) {
    LARGE_INTEGER q;
    if (frequency.QuadPart<=0 || !QueryPerformanceCounter(&q)) return 0;
    return q.QuadPart/frequency.QuadPart*1000+
        q.QuadPart%frequency.QuadPart*1000/frequency.QuadPart;
}
static int in_front(void) {
#ifdef CAMPFIRE_OFFLINE
    return fake_focus!=0;
#else
    DWORD pid=0;
    HWND window=GetForegroundWindow();
    return window && GetWindowThreadProcessId(window,&pid) &&
        pid==GetCurrentProcessId() && SDL_GetKeyboardFocus()!=NULL;
#endif
}
static int key_held(void) {
#ifdef CAMPFIRE_OFFLINE
    return down!=0;
#else
    int count=0;
    const Uint8 *keys=SDL_GetKeyboardState(&count);
    return down && keys && count>SDL_SCANCODE_F7 && keys[SDL_SCANCODE_F7]!=0;
#endif
}
static int conflict(void) {
    if (interrupted) return 1;
    if (!down) return 0;
#ifdef CAMPFIRE_OFFLINE
    return other_controls(fake_keys,SDL_NUM_SCANCODES,fake_buttons);
#else
    int count=0;
    const Uint8 *keys=SDL_GetKeyboardState(&count);
    return other_controls(keys,count,SDL_GetMouseState(NULL,NULL));
#endif
}
static int holding(void) {
    if (!lease || lease->magic!=WALK_MAGIC || !key_held() || conflict()) return 0;
    int64_t now=milliseconds(),pulse=lease->pulse;
    return pulse>0 && now>=pulse && now-pulse<=165;
}
/* Only a fresh, non-repeated F7 press can arm the device. All other input
 * is reduced to one stop bit. Do not consume or log the player's input. */
static int SDLCALL on_event(void *unused,SDL_Event *e) {
    (void)unused;
    switch (e->type) {
    case SDL_KEYDOWN: case SDL_KEYUP:
        if (e->key.keysym.scancode==SDL_SCANCODE_F7) {
            if (e->type==SDL_KEYUP) {
                if (InterlockedExchange(&down,0)) InterlockedExchange(&interrupted,1);
            } else if (!e->key.repeat) InterlockedExchange(&down,1);
            break;
        }
        if (down) InterlockedExchange(&interrupted,1);
        break;
    case SDL_WINDOWEVENT:
        if (e->window.event==SDL_WINDOWEVENT_FOCUS_LOST || e->window.event==SDL_WINDOWEVENT_MINIMIZED) {
            if (InterlockedExchange(&down,0)) InterlockedExchange(&interrupted,1);
        }
        break;
    case SDL_MOUSEMOTION:
        if (!e->motion.xrel && !e->motion.yrel) break;
        /* fall through */
    case SDL_MOUSEBUTTONDOWN: case SDL_MOUSEBUTTONUP: case SDL_MOUSEWHEEL:
    case SDL_CONTROLLERBUTTONDOWN: case SDL_JOYBUTTONDOWN: case SDL_TEXTINPUT:
    case SDL_QUIT:
        if (down) InterlockedExchange(&interrupted,1);
        break;
    }
    return 1;
}
/* Lua replaces a single line. Partial writes never refresh the lease. */
static int read_frame(StickFrame *out,const char run[32]) {
    HANDLE h=CreateFileW(frame_path,GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,
        NULL,OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL|FILE_FLAG_OPEN_REPARSE_POINT,NULL);
    if (h==INVALID_HANDLE_VALUE) return 0;
    char line[81];
    DWORD n=0;
    int ok=ReadFile(h,line,sizeof(line),&n,NULL)!=0;
    CloseHandle(h);
    return ok && parse_stick(line,n,run,out);
}
static int recent(Shared *m) {
    int64_t pulse=m->pulse,now=milliseconds();
    LONG magic=m->magic;
    return (magic==WALK_MAGIC || magic==PROBE_MAGIC) && m->owner && pulse>0 && now>=pulse && now-pulse<=165;
}
static void report(Shared *m,const WalkGate *g,const Stick *s) {
    InterlockedExchange(&m->applied,s->frames);
    InterlockedExchange(&m->phase,g->phase);
    InterlockedExchange64(&m->beat,milliseconds());
}
static int compatible(void) {
    SDL_version v;
    SDL_GetVersion(&v);
    return v.major==2 && v.minor==30 && v.patch==6 &&
        SDL_WasInit(SDL_INIT_GAMECONTROLLER)==SDL_INIT_GAMECONTROLLER;
}
typedef struct {
    WalkGate gate;
    Stick stick;
    char run[32];
    int listening;
} Session;
static int begin_session(Session *s,Shared *m) {
    if (!recent(m) || InterlockedCompareExchange(&m->native_pid,(LONG)GetCurrentProcessId(),0)) return 0;
    *s=(Session){0};
    s->stick.id=-1;
    s->gate.probe=m->magic==PROBE_MAGIC;
    memcpy(s->run,m->run,32);
    lease=m;
    InterlockedExchange(&interrupted,0);
    InterlockedExchange(&down,0);
    if (!compatible()) {
        halt(&s->gate,LOST_PAD);
    } else if (!s->gate.probe) {
        SDL_AddEventWatch(on_event,NULL);
        s->listening=1;
    }
    return 1;
}
static void end_session(Session *s) {
    if (s->listening) SDL_DelEventWatch(on_event,NULL);
    if (s->stick.joystick) detach(&s->stick);
    lease=NULL;
}
static void step_session(Session *s,Shared *m) {
    Stick *pad=&s->stick;
    WalkGate *g=&s->gate;
    if (!terminal(g->phase)) {
        StickFrame f;
        int valid=read_frame(&f,s->run);
        int free_pad=compatible() && (pad->joystick?!pad->invalid:SDL_NumJoysticks()==0);
        int64_t pulse=m->pulse;
        WalkInput sample={milliseconds(),pulse,in_front(),!g->probe && key_held(),!g->probe && conflict(),free_pad,valid?&f:NULL};
        if (!down && !g->held) InterlockedExchange(&interrupted,0);
        if (m->magic!=(g->probe?PROBE_MAGIC:WALK_MAGIC) || memcmp(m->run,s->run,32)) halt(g,NO_LEASE);
        else if (g->held && !sample.key) halt(g,STOPPED);
        else advance(g,&sample);
        /* Detection mode cannot reach attach or publish, even when the
         * game is focused and the player happens to have F7 down. */
        if (g->probe) { report(m,g,pad);return; }
        /* Connect in neutral, then require new server & camera checks after
         * the host has had time to handle the arrival of the device. */
        if (g->phase==ARMING && !pad->joystick) {
            if (!holding() || !in_front()) halt(g,OVERRIDDEN);
            else if (!attach(pad)) halt(g,LOST_PAD);
            else g->press=milliseconds();
        }
        if (g->phase==DRIVING) {
            if (!pad->joystick) halt(g,LOST_PAD);
            if (g->phase==DRIVING) {
                int64_t until=g->last_frame+140;
                if (until>pulse+165) until=pulse+165;
                if (until>g->since+4000) until=g->since+4000;
                if (!holding() || !in_front() || milliseconds()>until ||
                    !publish(pad,g->current.x,g->current.y,until)) halt(g,LOST_PAD);
            }
        }
    }
    if (terminal(g->phase) && pad->joystick) publish(pad,0,0,0);
    report(m,g,pad);
}
#ifndef CAMPFIRE_OFFLINE
/* The mapping exists only during one explicit request. No file is opened
 * while idle. The desktop stops renewing it if its UI thread is blocked. */
static DWORD WINAPI watch(LPVOID unused) {
    (void)unused;
    DWORD pid=GetCurrentProcessId();
    for (;;) {
        Sleep(180);
        HANDLE mapping=OpenFileMappingW(FILE_MAP_READ|FILE_MAP_WRITE,FALSE,map_name);
        if (!mapping) continue;
        Shared *m=(Shared *)MapViewOfFile(mapping,FILE_MAP_READ|FILE_MAP_WRITE,0,0,sizeof(Shared));
        CloseHandle(mapping);
        if (!m) continue;
        Session s;
        if (begin_session(&s,m)) {
            do {
                step_session(&s,m);
                if (terminal(s.gate.phase)) break;
                Sleep(12);
            } while (m->native_pid==(LONG)pid && recent(m));
            if (!terminal(s.gate.phase)) {
                halt(&s.gate,NO_LEASE);
                if (s.stick.joystick) publish(&s.stick,0,0,0);
                report(m,&s.gate,&s.stick);
            }
            /* Let the game sample neutral before removing only our device. */
            if (s.stick.joystick) Sleep(120);
            end_session(&s);
        }
        UnmapViewOfFile(m);
    }
}
__declspec(dllexport) void __cdecl Init(void) {
    static LONG once;
    if (InterlockedExchange(&once,1)) return;
    WCHAR image[1024];
    DWORD n=GetModuleFileNameW(NULL,image,1024);
    if (!n || n>=1024) return;
    const WCHAR *name=wcsrchr(image,L'\\');
    if (!name || (_wcsicmp(name+1,L"bg3.exe") && _wcsicmp(name+1,L"bg3_dx11.exe"))) return;
    /* Once started, the host must keep this module available for callbacks. */
    HMODULE self;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
            (LPCWSTR)&Init,&self)) return;
    const WCHAR tail[]=L"\\Larian Studios\\Baldur's Gate 3\\Script Extender\\Campfire\\stride.txt";
    n=GetEnvironmentVariableW(L"LOCALAPPDATA",frame_path,1024);
    if (!n || n+sizeof(tail)/sizeof(*tail)>1024 || frame_path[1]!=L':' || frame_path[2]!=L'\\') return;
    memcpy(frame_path+n,tail,sizeof(tail));
    if (!QueryPerformanceFrequency(&frequency) || !frequency.QuadPart) return;
    HANDLE h=CreateThread(NULL,0,watch,NULL,0,NULL);
    if (h) CloseHandle(h);
}
#endif
