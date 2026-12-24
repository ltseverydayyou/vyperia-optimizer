package com.vyperia.optimizer;

import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** GPU stats show observed API usage since framework collection, not an asserted current backend. */
final class GpuDiagnostics {
    static String observed(String raw, String pkg, String gfx, String pids) {
        StringBuilder out = new StringBuilder();
        String pipeline = PerformanceDiagnostics.field(gfx, "^Pipeline=(.+)$");
        if (!pipeline.isEmpty()) out.append("Android HWUI pipeline: ").append(pipeline).append("\n");
        String frames = PerformanceDiagnostics.field(gfx, "^Total frames rendered:\\s*(\\d+)");
        String janky = PerformanceDiagnostics.field(gfx, "^Janky frames:\\s*(.+)$");
        if (!frames.isEmpty() && !janky.isEmpty())
            out.append("HWUI frames since counter start: ").append(frames).append("\nJank: ").append(janky).append("\n");
        Matcher block = Pattern.compile("(?m)^appPackageName\\s*=\\s*" + Pattern.quote(pkg)
                + "\\s*$([\\s\\S]*?)(?=^appPackageName\\s*=|\\z)").matcher(raw);
        if (block.find()) {
            String body = block.group(1);
            out.append("\nGPU service recorded:\n");
            appendFlag(out, body, "createdGlesContext", "Created OpenGL ES context");
            appendFlag(out, body, "createdVulkanDevice", "Created Vulkan device");
            appendFlag(out, body, "createdVulkanSwapchain", "Created Vulkan swapchain");
            appendFlag(out, body, "angleInUse", "Used ANGLE");
        } else out.append("\nGPU service has no readable record for this app. Open the app and check again.\n");
        if (pids.trim().matches("\\d+(?:\\s+\\d+)*")) {
            long sum = 0;
            boolean found = false;
            for (String pid : pids.trim().split("\\s+")) {
                Matcher bytes = Pattern.compile("(?m)^Proc " + Pattern.quote(pid) + " total: (\\d+)\\s*$").matcher(raw);
                if (bytes.find()) { sum += Long.parseLong(bytes.group(1)); found = true; }
            }
            if (found) out.append(String.format(Locale.ROOT, "\nReported GPU memory for matching PIDs: %.1f MiB\n", sum/1048576.0));
        }
        return out.append("\nGPU service counters can include earlier launches. HWUI is Android UI rendering, not necessarily a game's renderer. An app may use both graphics APIs. This is diagnostic only.").toString();
    }

    private static void appendFlag(StringBuilder out, String raw, String key, String label) {
        String value = PerformanceDiagnostics.field(raw, "^" + key + "\\s*=\\s*([01])\\s*$");
        if (!value.isEmpty()) out.append(label).append(": ").append(value.equals("1") ? "Yes" : "Not recorded").append("\n");
    }

    static String device(String egl, String vulkan, String hwui, boolean angle, String production, String developer) {
        return "Native OpenGL ES driver: " + known(egl) + "\nNative Vulkan driver: " + known(vulkan)
                + "\nAndroid HWUI preference: " + known(hwui)
                + "\nANGLE translation: " + (angle ? "Available" : "Not exposed by this device")
                + "\nStable game driver: " + known(production) + "\nDeveloper driver: " + known(developer)
                + "\n\nANGLE translates OpenGL ES calls to Vulkan. Native Vulkan apps choose their own renderer. No system preference can convert arbitrary Vulkan applications into OpenGL ES apps. A driver preference alone does not guarantee more FPS.";
    }

    private static String known(String value) { return value == null || value.isEmpty() ? "Unavailable or Android default" : value; }
}
