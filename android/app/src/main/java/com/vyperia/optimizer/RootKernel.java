package com.vyperia.optimizer;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.TreeMap;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class RootKernel {
    private static final String CPU = "/sys/devices/system/cpu/cpufreq/";
    private static final String GPU = "/sys/class/kgsl/kgsl-3d0/";
    static final String GPU_CAP = GPU + "max_pwrlevel";
    static final String SWAP = "/proc/sys/vm/swappiness";
    static final String CLUSTER = "/proc/sys/vm/page-cluster";
    private static final Pattern BOOT = Pattern.compile("[0-9a-fA-F-]{36}");
    private static final Pattern WORD = Pattern.compile("[a-zA-Z0-9_-]{1,48}");
    private static final Pattern POLICY = Pattern.compile(CPU + "(policy[0-9]+)/related_cpus");
    private static final Pattern QUEUE = Pattern.compile("/sys/class/block/([a-z][a-z0-9-]{0,31})/queue/(scheduler|read_ahead_kb)");
    private static final Pattern ACTIVE = Pattern.compile("\\[([^\\[\\]]+)\\]");
    private static final String PROBE = """
            show() {
                [ -r "$1" ] || return 0
                value=$(cat "$1" 2>/dev/null) || return 0
                printf '%s\\t%s\\n' "$1" "$value"
            }
            queues() {
                local name="$1" depth="$2" dir leaf found=0
                [ "$depth" -lt 8 ] || return 0
                dir="/sys/class/block/$name"
                [ -d "$dir" ] || return 0
                for leaf in "$dir/slaves/"*; do
                    [ -e "$leaf" ] || continue
                    found=1
                    queues "$(basename "$leaf")" "$((depth + 1))"
                done
                [ "$found" -eq 0 ] || return 0
                if [ -f "$dir/partition" ]; then
                    dir=$(readlink -f "$dir") || return 0
                    dir="/sys/class/block/$(basename "$(dirname "$dir")")"
                fi
                show "$dir/queue/scheduler"
            }
            printf 'boot\\t%s\\n' "$(cat /proc/sys/kernel/random/boot_id 2>/dev/null)"
            for d in /sys/devices/system/cpu/cpufreq/policy*; do
                [ -d "$d" ] || continue
                for n in related_cpus scaling_governor scaling_available_governors scaling_cur_freq scaling_min_freq scaling_max_freq cpuinfo_max_freq scaling_available_frequencies; do
                    show "$d/$n"
                done
            done
            for n in gpu_model gpuclk temp gpu_busy_percentage num_pwrlevels gpu_available_frequencies max_pwrlevel min_pwrlevel; do
                show "/sys/class/kgsl/kgsl-3d0/$n"
            done
            for f in /proc/sys/vm/swappiness /proc/sys/vm/page-cluster /sys/block/zram0/disksize /sys/block/zram0/mm_stat /sys/block/zram0/comp_algorithm; do
                show "$f"
            done
            data=$(awk '$2=="/data" {print $1; exit}' /proc/mounts)
            case "$data" in
                /dev/block/*)
                    dev=$(basename "$(readlink -f "$data")")
                    if [ -d "/sys/class/block/$dev" ]; then
                        show "/sys/class/block/$dev/queue/read_ahead_kb"
                        queues "$dev" 0
                    fi
                    ;;
            esac
            if /system/bin/pm help 2>/dev/null | grep -Fq -- '--cache-only'; then
                printf 'cache\\t1\\n'
            fi
            """;

    static Snapshot scan() {
        return parse(run(PROBE));
    }

    static Snapshot parse(String output) {
        Map<String, String> rows = new TreeMap<>();
        for (String row : output.split("\n")) {
            int tab = row.indexOf('\t');
            if (tab > 0) rows.put(row.substring(0, tab), row.substring(tab + 1).trim());
        }
        String boot = get(rows, "boot");
        if (!BOOT.matcher(boot).matches()) throw new IllegalStateException("Android did not report the current kernel session.");
        List<Section> groups = new ArrayList<>();
        cpu(rows, groups);
        gpu(rows, groups);
        memory(rows, groups);
        storage(rows, groups);
        return new Snapshot(boot, get(rows, "cache").equals("1"), groups);
    }

    private static void cpu(Map<String, String> rows, List<Section> groups) {
        for (String key : rows.keySet()) {
            Matcher match = POLICY.matcher(key);
            if (!match.matches()) continue;
            String policy = match.group(1);
            String dir = CPU + policy + "/";
            String cpus = get(rows, key);
            String cores = cpus.matches("[0-9 ,\\-]{1,120}") ? "Cores " + cpus : policy;
            long cur = number(get(rows, dir + "scaling_cur_freq"));
            long floor = number(get(rows, dir + "scaling_min_freq"));
            long cap = number(get(rows, dir + "scaling_max_freq"));
            String info = cores + (cur > 0 ? "  ·  " + mhz(cur, 1000) + " now" : "");
            if (floor > 0 && cap >= floor) info += "\n" + mhz(floor, 1000) + " to " + mhz(cap, 1000);
            Section group = new Section("CPU · " + policy, info);
            Map<String, String> govs = choices(get(rows, dir + "scaling_available_governors"));
            govs.remove("userspace");
            addChoices(group, dir + "scaling_governor", "Governor", get(rows, dir + "scaling_governor"), govs);

            long max = number(get(rows, dir + "cpuinfo_max_freq"));
            Map<String, String> caps = new LinkedHashMap<>();
            for (String word : words(get(rows, dir + "scaling_available_frequencies"))) {
                long value = number(word);
                if (value > 0 && value >= floor && value <= max) caps.put(word, mhz(value, 1000));
            }
            if (floor > 0 && max >= cap && cap >= floor && caps.size() > 1) {
                caps.putIfAbsent(Long.toString(cap), mhz(cap, 1000));
                group.controls.add(new Control(dir + "scaling_max_freq", "Maximum clock", Long.toString(cap), caps, floor, max, ""));
            }
            groups.add(group);
        }
    }

    private static void gpu(Map<String, String> rows, List<Section> groups) {
        String model = get(rows, GPU + "gpu_model");
        if (model.isEmpty() || model.length() > 60) return;
        long clock = number(get(rows, GPU + "gpuclk"));
        long temp = number(get(rows, GPU + "temp"));
        String info = model + (clock > 0 ? "  ·  " + mhz(clock, 1000000) + " now" : "");
        if (temp >= 1000 && temp <= 160000) info += String.format(Locale.getDefault(), "  ·  %.1f °C", temp / 1000d);
        Section group = new Section("GPU", info);
        String busy = get(rows, GPU + "gpu_busy_percentage");
        if (busy.matches("[0-9]{1,3}\\s*%")) group.info += "\nGPU busy " + busy;

        String[] steps = words(get(rows, GPU + "gpu_available_frequencies"));
        long count = number(get(rows, GPU + "num_pwrlevels"));
        long ceiling = number(get(rows, GPU_CAP));
        long floor = number(get(rows, GPU + "min_pwrlevel"));
        if (ceiling >= 0 && floor >= ceiling && floor < steps.length
                && (count == steps.length || count == steps.length + 1)) {
            Map<String, String> caps = new LinkedHashMap<>();
            long prev = Long.MAX_VALUE;
            for (int i = 0; i <= floor; i++) {
                long freq = number(steps[i]);
                if (freq <= 0 || freq >= prev) { caps.clear(); break; }
                caps.put(Integer.toString(i), mhz(freq, 1000000));
                prev = freq;
            }
            addChoices(group, GPU_CAP, "Maximum clock", Long.toString(ceiling), caps);
        }
        groups.add(group);
    }

    private static void memory(Map<String, String> rows, List<Section> groups) {
        long size = number(get(rows, "/sys/block/zram0/disksize"));
        String info = "Tune how Android uses swap.";
        if (size > 0) {
            info = "ZRAM " + AndroidTools.bytes(size);
            String algorithm = active(get(rows, "/sys/block/zram0/comp_algorithm"));
            String[] stats = words(get(rows, "/sys/block/zram0/mm_stat"));
            if (!algorithm.isEmpty()) info += "  ·  " + algorithm;
            if (stats.length >= 3 && number(stats[2]) >= 0) info += "\n" + AndroidTools.bytes(number(stats[2])) + " RAM used for compressed swap";
        }
        Section group = new Section("Memory and swap", info);
        numeric(group, SWAP, "Swappiness", get(rows, SWAP), 0, 200, "");
        numeric(group, CLUSTER, "Swap read-ahead", get(rows, CLUSTER), 0, 8, "");
        if (size > 0 || !group.controls.isEmpty()) groups.add(group);
    }

    private static void storage(Map<String, String> rows, List<Section> groups) {
        Section group = new Section("User data storage", "Settings for the drives and queue backing Android’s user data.");
        for (Map.Entry<String, String> row : rows.entrySet()) {
            Matcher match = QUEUE.matcher(row.getKey());
            if (!match.matches()) continue;
            String dev = match.group(1);
            String value = row.getValue();
            if (match.group(2).equals("scheduler"))
                addChoices(group, row.getKey(), "I/O scheduler · " + dev, active(value), choices(value.replace("[", "").replace("]", "")));
            else numeric(group, row.getKey(), "File read-ahead · " + dev, value, 0, 4096, " KiB");
        }
        if (!group.controls.isEmpty()) groups.add(group);
    }

    private static void addChoices(Section group, String key, String label, String value, Map<String, String> options) {
        if (options.size() > 1 && options.containsKey(value))
            group.controls.add(new Control(key, label, value, options, -1, -1, ""));
    }

    private static void numeric(Section group, String key, String label, String value, long low, long high, String unit) {
        long actual = number(value);
        if (actual >= low && actual <= high)
            group.controls.add(new Control(key, label, value, new LinkedHashMap<>(), low, high, unit));
    }

    static void write(Snapshot current, Control ctl, String target) {
        if (!allowedKey(ctl.key) || !WORD.matcher(ctl.value).matches() || !WORD.matcher(target).matches()
                || !BOOT.matcher(current.boot).matches() || !ctl.supports(target))
            throw new IllegalArgumentException("The kernel did not advertise this setting or value.");
        String read = ctl.key.endsWith("/scheduler")
                ? "cat \"$p\" | sed -n 's/.*\\[\\([^]]*\\)\\].*/\\1/p'"
                : "cat \"$p\"";
        String script = "[ \"$(cat /proc/sys/kernel/random/boot_id)\" = '" + current.boot + "' ] || exit 73\n"
                + "p='" + ctl.key + "'\n"
                + "[ \"$(" + read + ")\" = '" + ctl.value + "' ] || exit 74\n"
                + "printf '%s\\n' '" + target + "' > \"$p\" || exit 75\n"
                + read;
        String readback = run(script).trim();
        if (!readback.equals(target)) throw new IllegalStateException("The driver reported " + readback + " instead of " + target + ". Refresh to check the current value.");
    }

    private static boolean allowedKey(String key) {
        return key.equals(SWAP) || key.equals(CLUSTER) || key.equals(GPU_CAP) || QUEUE.matcher(key).matches()
                || key.matches(CPU + "policy[0-9]+/scaling_(governor|max_freq)");
    }

    static void clearCache(String pkg, int user) {
        if (!PackageRules.valid(pkg) || user < 0) throw new IllegalArgumentException("Invalid app or Android profile.");
        String result = run("/system/bin/pm clear --user " + user + " --cache-only '" + pkg + "'").trim();
        if (!result.equals("Success")) throw new IllegalStateException("Android could not clear this app’s cache.");
    }

    private static String run(String script) {
        OptimizerShell.Result result = OptimizerShell.runFor(18, "su", "-c",
                "[ \"$(/system/bin/id -u)\" = 0 ] || exit 72\n" + script);
        if (result.code == 0) return result.text;
        switch (result.code) {
            case 73: throw new IllegalStateException("Android has restarted. Scan the kernel controls again.");
            case 74: throw new IllegalStateException("The value changed before Vyperia could write it. Refresh and try again.");
            case 75: throw new IllegalStateException("The kernel refused this change.");
            default: throw new IllegalStateException("Root command could not finish. Check Vyperia’s access in your root manager and try again.");
        }
    }

    private static String get(Map<String, String> map, String key) { return map.getOrDefault(key, ""); }
    private static String[] words(String text) { return text.isEmpty() ? new String[0] : text.split("\\s+"); }
    private static long number(String text) {
        if (!text.matches("[0-9]{1,18}")) return -1;
        return Long.parseLong(text);
    }
    private static Map<String, String> choices(String text) {
        Map<String, String> options = new LinkedHashMap<>();
        for (String word : words(text)) if (WORD.matcher(word).matches()) options.put(word, word);
        return options;
    }
    private static String active(String text) {
        Matcher match = ACTIVE.matcher(text);
        return match.find() ? match.group(1) : "";
    }
    private static String mhz(long freq, int unit) {
        return freq % unit == 0 ? (freq / unit) + " MHz" : String.format(Locale.getDefault(), "%.1f MHz", (double) freq / unit);
    }

    static final class Snapshot {
        final String boot;
        final boolean cache;
        final List<Section> groups;

        Snapshot(String boot, boolean cache, List<Section> groups) {
            this.boot = boot;
            this.cache = cache;
            this.groups = groups;
        }

        Control find(String key) {
            for (Section group : groups) for (Control ctl : group.controls) if (ctl.key.equals(key)) return ctl;
            return null;
        }
    }

    static final class Section {
        final String title;
        String info;
        final List<Control> controls = new ArrayList<>();
        Section(String title, String info) { this.title = title; this.info = info; }
    }

    static final class Control {
        final String key, label, value, unit;
        final Map<String, String> options;
        final long low, high;

        Control(String key, String label, String value, Map<String, String> options, long low, long high, String unit) {
            this.key = key;
            this.label = label;
            this.value = value;
            this.options = options;
            this.low = low;
            this.high = high;
            this.unit = unit;
        }

        boolean supports(String text) {
            if (options.containsKey(text)) return true;
            long val = number(text);
            return low >= 0 && val >= low && val <= high
                    && (options.isEmpty() || key.endsWith("/scaling_max_freq"));
        }

        String format(String text) {
            String option = options.get(text);
            if (option != null) return option;
            if (key.endsWith("/scaling_max_freq") && number(text) > 0) return mhz(number(text), 1000);
            return text + unit;
        }
    }
}
