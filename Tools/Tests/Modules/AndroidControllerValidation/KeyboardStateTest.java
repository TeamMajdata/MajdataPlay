package net.majdata.majdataplay.androidcontroller;
public final class KeyboardStateTest {
    static int checks;
    static void check(boolean value,String message){checks++;if(!value)throw new AssertionError(message);}
    public static void main(String[] args){
        KeyboardState k=new KeyboardState();
        check(k.event(3,51,true,0),"initial press");check(k.mask()==1,"button 1");
        check(!k.event(3,51,true,1),"Android repeat ignored");check(!k.event(3,51,true,0),"duplicate zero repeat ignored");
        check(k.event(3,33,true,0),"simultaneous second press");check(k.mask()==3,"simultaneous bitmask");
        k.event(4,51,true,0);k.event(3,51,false,0);check(k.mask()==3,"other keyboard still holds key");
        k.event(4,51,false,0);check(k.mask()==2,"last release clears key");
        k.event(3,33,false,0);check(k.mask()==0,"all released");
        check(k.event(3,51,true,0),"immediate re-press");
        k.clear();check(k.mask()==0,"focus loss clears held state");
        check(!k.event(3,51,true,3),"repeat after focus loss does not rearm");check(k.mask()==0,"repeat remains unpressed");
        k.event(3,66,true,0);check(k.mask()==0,"unmapped Enter is not a game button");
        k.clear(); k.event(3,155,true,0); check(k.mask()==256,"P1 separate from ring buttons");
        k.event(3,155,true,1); check(k.mask()==256,"P1 held repeat");
        k.event(3,155,false,0); check(k.mask()==0,"P1 release");
        // Routing: only enabled, mapped keys are consumed, and never from a focused Unity text field.
        k=new KeyboardState();
        check(!k.route(3,66,true,0,true,false),"unmapped Enter reaches Unity");
        check(!k.route(3,66,true,1,true,false)&&!k.route(3,66,false,0,true,false),"its repeat and release follow it");
        check(!k.route(3,51,true,0,false,false)&&k.mask()==0,"mapped key with input off reaches Unity");
        check(!k.route(3,51,false,0,true,false),"its release follows it even after input is enabled");
        check(k.route(3,51,true,0,true,false)&&k.mask()==1,"mapped key with input on is a cabinet press");
        check(k.route(3,51,true,1,true,false)&&k.route(3,51,false,0,false,true)&&k.mask()==0,
                "a cabinet press keeps its repeat and release, whatever the later state");
        check(!k.route(3,51,true,0,true,true)&&k.mask()==0,"a press into a focused text field reaches Unity");
        check(!k.route(3,51,false,0,true,false)&&k.mask()==0,"and its release too, after focus is lost");
        check(k.route(3,33,true,0,true,false)&&k.mask()==2,"held before a text field takes focus");
        k.muteHeld();check(k.mask()==0,"focus releases it for the game");
        check(k.route(3,33,true,1,true,false)&&k.mask()==0,"its repeats stay consumed and released");
        check(k.route(3,33,false,0,true,false)&&k.mask()==0,"its release stays consumed");
        check(k.route(3,33,true,0,true,false)&&k.mask()==2,"a fresh press works again");
        k.clear();check(k.mask()==0,"clear");
        check(k.route(3,33,true,4,true,false)&&k.mask()==0,"a repeat after focus loss is swallowed without rearming");
        check(k.mapped(155)&&!k.mapped(66)&&!k.mapped(-1),"mapping lookup");
        // Review probe, as OniimaiController routes it: mapped key-down, then text focus before Unity polls.
        k=new KeyboardState();InputSnapshot s=new InputSnapshot();s.enabled(true);s.read(0);
        check(k.route(3,51,true,0,true,false),"mapped key-down is a cabinet press");s.keyboard(k.mask(),true);
        k.muteHeld();s.keyboardMuted(k.mask(),true);
        long[] f=s.read(1);
        check(k.mask()==0&&f[0]==0&&f[2]==0,"focus leaves keyboard mask 0, gameplay pulse 0 and click edge 0");
        check(k.route(3,51,false,0,true,true),"its release stays consumed");s.keyboard(k.mask(),true);
        check(s.read(2)[2]==0,"and produces no late click");
        System.out.println("PASS: "+checks+" keyboard-mapping checks");
    }
}
