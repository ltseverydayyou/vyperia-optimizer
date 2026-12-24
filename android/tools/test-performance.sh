#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
src=app/src/main/java/com/vyperia/optimizer
cp "$src"/{BenchmarkCore,PerformanceDiagnostics,GpuDiagnostics,PresetPolicy}.java "$tmp/"
cat > "$tmp/PerformanceTest.java" <<'JAVA'
package com.vyperia.optimizer;
import java.io.File;
final class PerformanceTest {
    static int checks;
    static void check(boolean value, String label) {
        if (!value) throw new AssertionError(label);
        checks++;
    }
    public static void main(String[] args) throws Exception {
        check(BenchmarkCore.median(new double[]{9, 2, 4}) == 4, "Median");
        check(BenchmarkCore.percentile(new double[]{5,1,2,4,3},5,.95)==5,"GPU p95");
        check(BenchmarkCore.percentile(new double[]{1,3,7,0},3,.5)==3,"GPU ignores unused slots");
        check(BenchmarkCore.percentile(new double[]{1,2,3},3,0)==1,"GPU minimum");
        check(PerformanceDiagnostics.pss("TOTAL PSS: 2048 TOTAL RSS: 4096\nTOTAL PSS: 1024") == 3072, "PSS total");
        check(PerformanceDiagnostics.pss("No process found") == 0, "No process");
        check(PerformanceDiagnostics.pss("Unavailable") == -1, "Unknown PSS");
        check(PerformanceDiagnostics.appMemory("TOTAL PSS: 2048 TOTAL RSS: 4096 TOTAL SWAP PSS: 1024").contains("2.0 MiB"), "App PSS");
        check(PerformanceDiagnostics.dexopt("[status=speed-profile] [reason=bg-dexopt]").contains("speed-profile"), "ART filter");
        check(PerformanceDiagnostics.memory("MemAvailable: 1000 kB\nMemTotal: 5000 kB\nSwapTotal: 3000 kB\nSwapFree: 1000 kB", "some avg10=1.30\nfull avg10=0.20").contains("1.30%"), "PSI");
        check(PerformanceDiagnostics.wifi("RSSI: -65, Tx Link speed: 500Mbps, Rx Link speed: 200Mbps, Frequency: 5180MHz\nsuccessfulTxPacketsPerSecond: 75\nretriedTxPacketsPerSecond: 25").contains("25.0%"), "Wi-Fi retry share");
        check(PerformanceDiagnostics.thermal("Thermal Status: 2\nTemperature{mValue=41.0, mType=2, mName=battery,").contains("Moderate"), "Thermal status");
        String observed=GpuDiagnostics.observed("appPackageName = com.sample.game\ncreatedGlesContext = 1\ncreatedVulkanDevice = 1\nangleInUse = 0\nappPackageName = com.other.game\ncreatedVulkanSwapchain = 1\nProc 123 total: 1048576\n", "com.sample.game", "Pipeline=Skia (Vulkan)\nTotal frames rendered: 19\nJanky frames: 2 (10.5%)", "123");
        check(observed.contains("Created OpenGL ES context: Yes"),"GPU GLES observation");
        check(observed.contains("Created Vulkan device: Yes"),"GPU Vulkan observation");
        check(!observed.contains("Created Vulkan swapchain: Yes"),"GPU app boundary");
        check(observed.contains("1.0 MiB"),"GPU matched PID memory");
        check(observed.contains("Not recorded"),"GPU unknown flag");
        check(GpuDiagnostics.observed("", "com.sample.game", "", "").contains("no readable record"),"GPU unavailable");
        check(GpuDiagnostics.device("adreno", "adreno", "skiavk", true, "", "vendor").contains("ANGLE translation: Available"),"GPU capabilities");
        check(PresetPolicy.knownToggle("0") && PresetPolicy.knownToggle("1"),"Known boolean");
        check(!PresetPolicy.knownToggle("null") && !PresetPolicy.knownToggle("unsupported"),"Unknown preference excluded");
        check(PresetPolicy.lowRate(new int[]{24,60,120})==60,"Battery preset chooses 60 Hz");
        check(PresetPolicy.lowRate(new int[]{90,120,165})==90,"Fallback to actual lowest refresh");
        check(PresetPolicy.highRate(new int[]{60,165,90})==165,"Highest actual refresh");
        try { PresetPolicy.highRate(new int[0]); throw new AssertionError("No rates"); }
        catch (IllegalArgumentException expected) {check(true,"Missing refresh rates rejected");}
        File dir = new File(args[0]);
        BenchmarkCore.Result result = BenchmarkCore.run(dir, () -> {});
        check(result.hash > 0 && result.copy > 0 && result.write > 0, "Positive throughput");
        check(dir.list().length == 0, "Temporary files removed");
        try {
            BenchmarkCore.run(dir, () -> {throw new IllegalStateException("guard");});
            throw new AssertionError("Guard should abort");
        } catch (IllegalStateException expected) {check("guard".equals(expected.getMessage()), "Thermal guard");}
        System.out.println("PASS: " + checks + " benchmark and diagnostic assertions");
    }
}
JAVA
mkdir -p "$tmp/classes" "$tmp/work"
javac -encoding UTF-8 -d "$tmp/classes" "$tmp"/*.java
java -cp "$tmp/classes" com.vyperia.optimizer.PerformanceTest "$tmp/work"
