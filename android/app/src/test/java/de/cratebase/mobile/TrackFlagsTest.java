package de.cratebase.mobile;
import org.junit.Test;
import java.util.*;
import static org.junit.Assert.*;
public final class TrackFlagsTest {
    @Test public void desktopTagRowsHaveUniquePersistentKeys(){assertEquals(18,TrackFlags.KEYS.length);assertEquals(18,new HashSet<>(Arrays.asList(TrackFlags.KEYS)).size());assertEquals("OK",TrackFlags.label("ok"));assertEquals("Remixes/Bootleg",TrackFlags.label("remixbootleg"));assertEquals("goodVibes",TrackFlags.property("goodvibes"));assertEquals("clubReady",TrackFlags.property("club"));assertEquals("remixBootleg",TrackFlags.property("remixbootleg"));assertTrue(TrackFlags.valid("classic"));assertFalse(TrackFlags.valid("not-a-tag"));}
}
