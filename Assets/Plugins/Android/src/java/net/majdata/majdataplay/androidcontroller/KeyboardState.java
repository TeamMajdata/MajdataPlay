package net.majdata.majdataplay.androidcontroller;
import java.util.HashSet;
import java.util.Set;

final class KeyboardState {
    final int[] map={51,33,32,31,52,54,29,45,155}; // ring A1-A8, P1 (numpad multiply)
    private final Set<Long> held=new HashSet<>();
    /** Keys whose press went to Unity; their repeats and release follow it there. */
    private final Set<Long> passed=new HashSet<>();
    /** Cabinet-held keys suppressed by a focused Unity text field until they are released. */
    private final Set<Long> muted=new HashSet<>();
    private static long key(int device,int code){return ((long)device<<32)|(code&0xffffffffL);}
    boolean event(int device,int code,boolean down,int repeat){
        long key=key(device,code);
        return down ? repeat==0&&held.add(key) : held.remove(key);
    }
    /** Returns whether a key code is assigned to a cabinet button. */
    boolean mapped(int code){for(int m:map)if(m>=0&&m==code)return true;return false;}
    /**
     * Routes a key of the selected cabinet keyboard and updates the held state. Only enabled, mapped keys
     * become cabinet presses, and never while a Unity text field has focus. A press keeps its owner until
     * release, so neither side sees half of a key.
     * @return True when the cabinet consumes the event; false passes it to Unity.
     */
    boolean route(int device,int code,boolean down,int repeat,boolean inputEnabled,boolean textFocused){
        long key=key(device,code);
        if(!down){
            muted.remove(key);
            if(held.remove(key))return true;
            passed.remove(key);
            return false;
        }
        if(held.contains(key))return true;
        if(passed.contains(key))return false;
        if(inputEnabled&&!textFocused&&mapped(code)){
            // A repeat without its press (after focus loss) is swallowed but does not rearm the button.
            if(repeat==0)held.add(key);
            return true;
        }
        passed.add(key);
        return false;
    }
    /** Releases held cabinet buttons for the game while a text field takes focus; their key-ups stay consumed. */
    void muteHeld(){muted.addAll(held);}
    int mask(){
        int result=0;
        for(long key:held){
            if(muted.contains(key))continue;
            for(int i=0;i<map.length;i++)if(map[i]>=0&&map[i]==(int)key)result|=1<<i;
        }
        return result;
    }
    void clear(){held.clear();passed.clear();muted.clear();}
}
