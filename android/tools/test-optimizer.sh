#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
src=app/src/main/java/com/vyperia/optimizer
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
cp "$src"/{CompatScale,DisplayOverride,FrameStats,RootKernel}.java "$tmp/"
cat > "$tmp/Stubs.java" <<'JAVA'
package com.vyperia.optimizer;
final class OptimizerShell {
    static final class Result { int code; String text; }
    static Result runFor(int timeout, String... args) { throw new AssertionError("Unexpected shell call"); }
}
final class PackageRules { static boolean valid(String pkg) { return pkg != null && pkg.matches("[a-zA-Z0-9_.]+"); } }
final class AndroidTools { static String bytes(long size) { return Long.toString(size); } }
JAVA
cat > "$tmp/Tests.java" <<'JAVA'
package com.vyperia.optimizer;
final class Tests {
    static int passed;
    static void check(boolean ok, String label) {
        if (!ok) throw new AssertionError(label);
        passed++;
    }
    static void mainTest() {
        String base = "---------------";
        for (int percent = 30; percent <= 90; percent += 5) {
            String value = CompatScale.target(base, percent);
            check(CompatScale.describe(value).equals(percent + "% resolution"), "Preset " + percent);
            check(CompatScale.target(value, 100).equals(base), "Reset " + percent);
        }
        check(DisplayOverride.preset("1216x2688", 90).equals("1094x2420"), "90 percent");
        check(DisplayOverride.preset("1216x2688", 50).equals("608x1344"), "50 percent");
        check(DisplayOverride.preset("1216x2688", 100).equals("default"), "Native");
        check(!DisplayOverride.valid("32x32"), "Reject tiny");
        StringBuilder frames = new StringBuilder();
        long now = 100_000_000_000L;
        for (int i = 0; i <= 60; i++) frames.append("0 ").append(now - 1_000_000_000L + 16_666_667L * i).append(" 0\n");
        frames.append("0 9223372036854775807 0\n");
        check(FrameStats.summarize(frames.toString(), now).startsWith("60.0 presented FPS"), "60 FPS");
        check(FrameStats.summarize(frames.toString(), now + 20_000_000_000L) == null, "Reject stale");
        check(FrameStats.summarize("0 0 0\n", now) == null, "Reject empty");
        String cpu = "/sys/devices/system/cpu/cpufreq/policy0/";
        String fixture = "boot\t12345678-1234-1234-1234-123456789abc\n"
                + cpu + "related_cpus\t0 1\n" + cpu + "scaling_min_freq\t300000\n"
                + cpu + "scaling_max_freq\t900000\n" + cpu + "cpuinfo_min_freq\t300000\n"
                + cpu + "cpuinfo_max_freq\t1200000\n" + cpu + "scaling_available_frequencies\t300000 600000 900000 1200000\n"
                + "write:" + cpu + "scaling_min_freq\t1\n"
                + "/proc/sys/vm/swappiness\t50\n";
        RootKernel.Snapshot snap = RootKernel.parse(fixture);
        RootKernel.Control min = snap.find(cpu + "scaling_min_freq");
        check(min != null && min.supports("600000"), "Advertised CPU minimum");
        check(!min.supports("1200000"), "Minimum cannot exceed maximum");
        check(snap.find("/proc/sys/vm/swappiness") == null, "Hide read-only control");
        check(snap.find(cpu + "scaling_max_freq") == null, "Hide read-only CPU maximum");
    }
    public static void main(String[] args) {
        mainTest();
        System.out.println("PASS: " + passed + " assertions");
    }
}
JAVA
javac -encoding UTF-8 -d "$tmp/classes" "$tmp"/*.java
java -cp "$tmp/classes" com.vyperia.optimizer.Tests
