/* This virtual device exists only in the host's SDL instance. The host owns
 * the event pump. Never pump events here or change a physical controller. */
#ifndef CAMPFIRE_STICK_H
#define CAMPFIRE_STICK_H
#define SDL_MAIN_HANDLED
#include <SDL.h>
#include <stdint.h>
#include <windows.h>

typedef struct {
    SDL_Joystick *joystick;
    SDL_JoystickID id;
    int x,y;
    int64_t until;
    LONG volatile invalid,frames;
} Stick;

/* A press that began before the event watch was installed has no down
 * event here. Inspect only the game's current input state, retain one bit. */
static int other_controls(const Uint8 *keys,int count,Uint32 buttons) {
    if (!keys || count!=SDL_NUM_SCANCODES || buttons) return 1;
    for (int i=0;i<count;i++) if (i!=SDL_SCANCODE_F7 && keys[i]) return 1;
    return 0;
}
static int64_t milliseconds(void);
static int holding(void);
static int in_front(void);
static int sole_device(Stick *s) {
    return s->joystick && SDL_NumJoysticks()==1 && SDL_JoystickIsVirtual(0) &&
        SDL_JoystickGetDeviceInstanceID(0)==s->id && SDL_JoystickGetAttached(s->joystick) &&
        SDL_JoystickGetPlayerIndex(s->joystick)==0 && SDL_IsGameController(0);
}
static int set_axes(Stick *s,int x,int y) {
    int a=SDL_JoystickSetVirtualAxis(s->joystick,0,(Sint16)(x*32767/1000));
    int b=SDL_JoystickSetVirtualAxis(s->joystick,1,(Sint16)(y*32767/1000));
    return a==0 && b==0;
}
/* SDL invokes Update under its joystick lock, just before applying virtual
 * axes. A delayed worker cannot keep the last direction alive on resume. */
static void SDLCALL refresh_stick(void *ptr) {
    Stick *s=(Stick *)ptr;
    if (!s->joystick) return;
    int64_t now=milliseconds();
    if (s->until && now>0 && now<=s->until && holding() && in_front() &&
        !s->invalid && sole_device(s) && set_axes(s,s->x,s->y)) {
        InterlockedIncrement(&s->frames);
        return;
    }
    if (s->until) InterlockedExchange(&s->invalid,1);
    set_axes(s,0,0);
}
static void detach(Stick *s) {
    SDL_LockJoysticks();
    if (s->joystick) {
        s->until=0;
        set_axes(s,0,0);
        SDL_JoystickClose(s->joystick);
        s->joystick=NULL;
    }
    if (s->id>=0) {
        for (int i=0;i<SDL_NumJoysticks();i++) {
            if (SDL_JoystickGetDeviceInstanceID(i)==s->id && SDL_JoystickIsVirtual(i)) {
                SDL_JoystickDetachVirtual(i);
                break;
            }
        }
    }
    s->id=-1;
    SDL_UnlockJoysticks();
}
static int attach(Stick *s) {
    SDL_LockJoysticks();
    if (s->joystick || SDL_NumJoysticks()!=0) {
        SDL_UnlockJoysticks();
        return 0;
    }
    SDL_VirtualJoystickDesc d={0};
    d.version=SDL_VIRTUAL_JOYSTICK_DESC_VERSION;
    d.type=SDL_JOYSTICK_TYPE_GAMECONTROLLER;
    d.naxes=2;
    d.axis_mask=(1u<<SDL_CONTROLLER_AXIS_LEFTX)|(1u<<SDL_CONTROLLER_AXIS_LEFTY);
    d.name="Campfire Walk Lab";
    d.userdata=s;
    d.Update=refresh_stick;
    int i=SDL_JoystickAttachVirtualEx(&d);
    int ok=0;
    if (i>=0) {
        s->id=SDL_JoystickGetDeviceInstanceID(i);
        if (s->id<0 && SDL_JoystickIsVirtual(i)) {
            /* The returned index is still ours under the joystick lock. */
            SDL_JoystickDetachVirtual(i);
        } else if (s->id>=0 && SDL_JoystickIsVirtual(i) && SDL_IsGameController(i)) {
            s->joystick=SDL_JoystickOpen(i);
            ok=sole_device(s);
        }
    }
    SDL_UnlockJoysticks();
    if (!ok) detach(s);
    return ok;
}
static int publish(Stick *s,int x,int y,int64_t until) {
    SDL_LockJoysticks();
    int ok=sole_device(s) && !s->invalid;
    s->x=x;
    s->y=y;
    s->until=ok?until:0;
    if (!ok || !until) {
        if (s->joystick) set_axes(s,0,0);
    }
    SDL_UnlockJoysticks();
    return ok;
}
#endif
