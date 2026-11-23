package de.cratebase.mobile;
public final class TrackFlags {
    private TrackFlags(){}
    public static final String[] KEYS={"club","extended","intro","ok","chill","trash","melodic","abriss","banger","kinky","goodvibes","depressed","remixbootleg","party","classic","dark","uplifting","oldschool"};
    public static final String[] LABELS={"Club","Extended","Intro","OK","Chill","Trash","Melodic","Abriss","Banger","Kinky","Good Vibes","Depressed","Remixes/Bootleg","Party","Classic","Dark","Uplifting","Oldschool"};
    public static String property(String key){return key.equals("club")?"clubReady":key.equals("goodvibes")?"goodVibes":key.equals("remixbootleg")?"remixBootleg":key;}
    public static String label(String key){for(int i=0;i<KEYS.length;i++)if(KEYS[i].equals(key))return LABELS[i];return key;}
    public static boolean valid(String key){for(String value:KEYS)if(value.equals(key))return true;return false;}
}
