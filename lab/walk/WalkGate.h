/* One lease and one deliberate press per short walk. No operating system
 * input, game objects, files or SDL calls belong in this state machine. */
#ifndef CAMPFIRE_WALK_GATE_H
#define CAMPFIRE_WALK_GATE_H
#include <stdint.h>
#include <stddef.h>
#include <string.h>

enum WalkPhase {
    LOOKING=1, RELEASE_FIRST, READY, ARMING, DRIVING, LANDED,
    STOPPED, LOST_FOCUS, OVERRIDDEN, NO_ROUTE, NO_LEASE,
    BUSY_PAD, LOST_PAD, DEADLINE, INVALID, WRONG_CLOCK, NO_CLIENT,
    STUCK, UNEXPECTED_MOTION, NO_CAMERA, UNSAFE_GROUND, DANGER, CHANGED, INSPECTED
};

typedef struct {
    int64_t stamp;
    int x,y;
    char kind;
} StickFrame;

typedef struct {
    int phase, count, held, started, needs_release, moved, probe;
    int64_t born, last, first, press, since, last_frame;
    StickFrame current;
} WalkGate;

typedef struct {
    int64_t now,pulse;
    int focused, key, interrupted, device_ok;
    const StickFrame *frame;
} WalkInput;

static int read_int(const char **pos,const char *end,int digits,int64_t *result) {
    const char *p=*pos;
    int64_t n=0;
    if (p==end || *p<'0' || *p>'9') return 0;
    if (*p=='0' && p+1<end && p[1]!=' ') return 0;
    while (p<end && *p>='0' && *p<='9') {
        if (!digits--) return 0;
        n=n*10+(*p++-'0');
    }
    *result=n;
    *pos=p;
    return 1;
}
static int axis(const char **pos,const char *end,int *value) {
    int negative=*pos<end && **pos=='-';
    int64_t n;
    if (negative) ++*pos;
    if (!read_int(pos,end,3,&n) || n>470 || (negative && !n)) return 0;
    *value=negative?-(int)n:(int)n;
    return 1;
}
/* The only file the native mod can consume is one tiny, freshly issued
 * stick sample. It never accepts keystrokes, coordinates or button codes. */
static int parse_stick(const char *data,size_t size,const char *run,StickFrame *out) {
    if (size<45 || size>80 || data[size-1]!='!' || memcmp(data,"CW1 ",4) || memcmp(data+4,run,32)) return 0;
    for (int i=4;i<36;i++)
        if (!(data[i]>='a' && data[i]<='f') && !(data[i]>='0' && data[i]<='9')) return 0;
    const char *p=data+36,*end=data+size-1;
    StickFrame f={0};
    if (*p++!=' ' || !read_int(&p,end,15,&f.stamp) || f.stamp<1 ||
        end-p<6 || *p++!=' ') return 0;
    f.kind=*p++;
    if (*p++!=' ' || !axis(&p,end,&f.x) || p==end || *p++!=' ' ||
        !axis(&p,end,&f.y) || p!=end) return 0;
    int power=f.x*f.x+f.y*f.y;
    if (f.kind=='D' || f.kind=='P') {
        if (power<330*330 || power>470*470) return 0;
    } else if (power || !f.kind || !strchr("KZXCBHV",f.kind)) return 0;
    *out=f;
    return 1;
}
static int terminal(int phase) { return phase>=LANDED; }
static int halt(WalkGate *g,int phase) {
    g->current.x=g->current.y=0;
    if (!terminal(g->phase)) g->phase=phase;
    return g->phase;
}
static int enter(WalkGate *g,int phase) {
    g->phase=phase;
    return phase;
}
static int advance(WalkGate *g,const WalkInput *in) {
    if (terminal(g->phase)) return g->phase;
    int64_t now=in->now;
    if (now<1 || now>INT64_C(999999999999999) || (g->last && now<g->last))
        return halt(g,WRONG_CLOCK);
    if (!g->born) g->born=now;
    if (in->pulse<1 || in->pulse>now || now-in->pulse>165)
        return halt(g,NO_LEASE);
    if ((g->last && now-g->last>150) || now-g->born>20000 ||
        (g->started && now-g->since>4000)) return halt(g,DEADLINE);
    g->last=now;
    if (!in->device_ok) return halt(g,g->started?LOST_PAD:BUSY_PAD);
    if (g->held && (!in->focused || in->interrupted || !in->key))
        return halt(g,!in->focused?LOST_FOCUS:in->interrupted?OVERRIDDEN:STOPPED);
    if (in->key && in->interrupted) return halt(g,OVERRIDDEN);
    if (g->probe && !in->focused) g->count=0;
    if (in->frame) {
        StickFrame f=*in->frame;
        if (f.stamp>now || f.stamp<g->last_frame) return halt(g,WRONG_CLOCK);
        if (f.kind=='X') return halt(g,NO_ROUTE);
        if (f.kind=='C') return halt(g,NO_CAMERA);
        if (f.kind=='B') return halt(g,UNSAFE_GROUND);
        if (f.kind=='H') return halt(g,DANGER);
        if (f.kind=='V') return halt(g,CHANGED);
        if (now-f.stamp>140) return halt(g,NO_ROUTE);
        if ((f.kind=='K')!=g->probe) return halt(g,INVALID);
        if (f.kind=='Z') return halt(g,g->started && g->moved && f.stamp>g->last_frame &&
            f.stamp-g->last_frame<=150?LANDED:NO_ROUTE);
        if (f.kind=='D') {
            if (!g->started || f.stamp<=g->since) return halt(g,UNEXPECTED_MOTION);
            g->moved=1;
        } else if (g->moved) return halt(g,UNEXPECTED_MOTION);
        if (f.stamp==g->last_frame && (f.kind!=g->current.kind || f.x!=g->current.x || f.y!=g->current.y))
            return halt(g,INVALID);
        if (f.stamp>g->last_frame) {
            if (g->last_frame && f.stamp-g->last_frame>150) return halt(g,NO_ROUTE);
            if (!g->count) g->first=f.stamp;
            g->count++;
            g->current=f;
            g->last_frame=f.stamp;
        }
    }
    if (g->last_frame && now-g->last_frame>140) return halt(g,NO_ROUTE);
    if (g->started && !g->moved && now-g->since>550) return halt(g,STUCK);
    if (!g->last_frame && now-g->born>2500) return halt(g,NO_CLIENT);
    if (g->probe) {
        if (!in->focused || !in->frame) {
            if (!in->focused) g->count=0;
            return enter(g,LOOKING);
        }
        return g->count>=3 && now-g->first>=110 && g->last_frame-g->first>=100
            ?halt(g,INSPECTED):enter(g,LOOKING);
    }
    if (!in->focused || g->count<3 || now-g->first<110) {
        g->needs_release=1;
        return enter(g,LOOKING);
    }
    if (!in->key) {
        g->needs_release=0;
        return enter(g,READY);
    }
    if (g->needs_release || !g->phase) return enter(g,RELEASE_FIRST);
    if (!g->held) {
        g->press=now;
        g->held=1;
    }
    if (now-g->press<180 || g->last_frame<g->press+100) return enter(g,ARMING);
    if (!g->started) {
        g->started=1;
        g->since=now;
    }
    return enter(g,DRIVING);
}
#endif
