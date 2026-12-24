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
    static final String GPU_FLOOR = GPU + "min_pwrlevel";
    private static final String VM = "/proc/sys/vm/";
    private static final String NET = "/proc/sys/net/ipv4/";
    private static final String BAT = "/sys/class/power_supply/battery/";
    private static final String FAN = "/sys/kernel/fan/";
    private static final String TOUCH = "/proc/touchscreen/";
    static final String CHARGE = "/sys/class/zte_power_supply/zte_battery/battery_charging_enabled";
    static final String SWAP = "/proc/sys/vm/swappiness";
    static final String CLUSTER = "/proc/sys/vm/page-cluster";
    private static final Pattern BOOT = Pattern.compile("[0-9a-fA-F-]{36}");
    private static final Pattern WORD = Pattern.compile("[a-zA-Z0-9_.-]{1,48}");
    private static final Pattern DEVFREQ = Pattern.compile("/sys/class/devfreq/([0-9a-f]{1,16}[.](?:ufshc|qcom,kgsl-3d0))/(governor|min_freq|max_freq|polling_interval|cur_freq|available_frequencies|available_governors)");
    private static final Pattern SCHED = Pattern.compile("/dev/cpuctl/(top-app|foreground|background)/cpu[.]uclamp[.](min|max|latency_sensitive)");
    private static final Pattern POLICY = Pattern.compile(CPU + "(policy[0-9]+)/related_cpus");
    private static final Pattern QUEUE = Pattern.compile("/sys/class/block/([a-z][a-z0-9-]{0,31})/queue/(scheduler|read_ahead_kb|nr_requests|rq_affinity|nomerges|io_poll)");
    private static final Pattern ACTIVE = Pattern.compile("\\[([^\\[\\]]+)\\]");
    private static final String PROBE = """
            show() {
                [ -r "$1" ] || return 0
                value=$(cat "$1" 2>/dev/null) || return 0
                printf '%s\\t%s\\n' "$1" "$value"
                if [ -w "$1" ] && stat -c %A "$1" 2>/dev/null | grep -q w; then
                    printf 'write:%s\\t1\\n' "$1"
                fi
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
                show "$dir/queue/nr_requests"
                show "$dir/queue/read_ahead_kb"
                for n in rq_affinity nomerges io_poll; do show "$dir/queue/$n"; done
            }
            printf 'boot\\t%s\\n' "$(cat /proc/sys/kernel/random/boot_id 2>/dev/null)"
            printf 'model\\t%s\\n' "$(getprop ro.product.model)"
            for d in /sys/devices/system/cpu/cpufreq/policy*; do
                [ -d "$d" ] || continue
                for n in related_cpus scaling_governor scaling_available_governors scaling_cur_freq scaling_min_freq scaling_max_freq cpuinfo_max_freq cpuinfo_min_freq scaling_available_frequencies scaling_boost_frequencies boost cpuinfo_avg_freq energy_performance_preference energy_performance_available_preferences; do
                    show "$d/$n"
                done
            done
            for n in gpu_model gpuclk temp gpu_busy_percentage num_pwrlevels gpu_available_frequencies max_pwrlevel min_pwrlevel idle_timer thermal_pwrlevel preemption default_pwrlevel; do
                show "/sys/class/kgsl/kgsl-3d0/$n"
            done
            for d in /sys/class/devfreq/*.ufshc /sys/class/devfreq/*.qcom,kgsl-3d0; do
                [ -d "$d" ] || continue
                for n in governor available_governors min_freq max_freq cur_freq available_frequencies polling_interval; do show "$d/$n"; done
            done
            for d in /dev/cpuctl/top-app /dev/cpuctl/foreground /dev/cpuctl/background; do
                for n in min max latency_sensitive; do show "$d/cpu.uclamp.$n"; done
            done
            cpu_sample() { awk '/^cpu / { idle=$5+$6; total=0; for(i=2;i<=9;i++)total+=$i; print idle,total; exit }' /proc/stat; }
            first=$(cpu_sample)
            sleep 0.3
            last=$(cpu_sample)
            printf 'cpuload\\t%s\\n' "$(awk -v a="$first" -v b="$last" 'BEGIN{split(a,x," ");split(b,y," ");t=y[2]-x[2];i=y[1]-x[1];if(t>0&&i>=0&&i<=t)printf "%.1f",100*(t-i)/t}')"
            for f in /proc/sys/vm/swappiness /proc/sys/vm/page-cluster /sys/block/zram0/disksize /sys/block/zram0/mm_stat /sys/block/zram0/comp_algorithm; do
                show "$f"
            done
            for n in vfs_cache_pressure dirty_background_ratio dirty_ratio dirty_background_bytes dirty_bytes dirty_writeback_centisecs dirty_expire_centisecs compaction_proactiveness watermark_scale_factor; do
                show "/proc/sys/vm/$n"
            done
            for n in tcp_congestion_control tcp_available_congestion_control tcp_slow_start_after_idle tcp_ecn tcp_mtu_probing tcp_fastopen tcp_notsent_lowat tcp_limit_output_bytes tcp_autocorking; do
                show "/proc/sys/net/ipv4/$n"
            done
            for n in capacity status health temp cycle_count charge_full charge_full_design current_now voltage_now charge_control_start_threshold charge_control_end_threshold; do
                show "/sys/class/power_supply/battery/$n"
            done
            case "$(getprop ro.product.model)" in NX809J|NX819J)
                for n in fan_enable fan_speed_level fan_speed_count; do show "/sys/kernel/fan/$n"; done
                for n in tp_report_rate touch_high_perf_en follow_hand_level sensibility stability_level rotation_limit_level; do show "/proc/touchscreen/$n"; done
                show /sys/class/zte_power_supply/zte_battery/battery_charging_enabled
            ;; esac
            for d in /sys/class/thermal/thermal_zone*; do
                t=$(cat "$d/type" 2>/dev/null)
                case "$t" in cpu-[0-9]*|cpullc-*|gpuss-*|skin|battery)
                    case "$t" in *trip*) continue;; esac
                    v=$(cat "$d/temp" 2>/dev/null)
                    printf 'temp:%s\\t%s\\n' "$t" "$v"
                    ;;
                esac
            done
            for n in cpu memory io; do
                [ -r /proc/pressure/$n ] && printf 'psi:%s\\t%s\\n' "$n" "$(awk '/^some / {print $2; exit}' /proc/pressure/$n 2>/dev/null)"
            done
            for n in MemTotal MemAvailable SwapTotal SwapFree Dirty Writeback; do
                printf 'mem:%s\\t%s\\n' "$n" "$(awk -v k="$n:" '$1==k {print $2; exit}' /proc/meminfo)"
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
        pressure(rows, groups);
        cpu(rows, groups);
        gpu(rows, groups);
        devfreq(rows, groups);
        scheduler(rows, groups);
        memory(rows, groups);
        storage(rows, groups);
        network(rows, groups);
        battery(rows, groups);
        cooling(rows, groups);
        touch(rows, groups);
        for (Section group : groups) group.controls.removeIf(ctl -> !get(rows, "write:" + ctl.key).equals("1"));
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
            addChoices(group, dir + "energy_performance_preference", "Energy/performance preference",
                    get(rows, dir + "energy_performance_preference"), choices(get(rows, dir + "energy_performance_available_preferences")));
            if (words(get(rows, dir + "scaling_boost_frequencies")).length > 0) {
                addChoices(group, dir + "boost", "Hardware frequency boost", get(rows, dir + "boost"), named("0", "Disabled", "1", "Enabled"));
                group.info += "\nDriver advertises extra boost clock steps; normal thermal limits remain.";
            }
            long avg = number(get(rows, dir + "cpuinfo_avg_freq"));
            if (avg > 0) group.info += "\nHardware average: " + mhz(avg, 1000);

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
            long min = number(get(rows, dir + "cpuinfo_min_freq"));
            Map<String, String> floors = new LinkedHashMap<>();
            for (String word : words(get(rows, dir + "scaling_available_frequencies"))) {
                long value = number(word);
                if (value >= min && value <= cap && value > 0) floors.put(word, mhz(value, 1000));
            }
            if (min > 0 && floor >= min && floor <= cap && floors.size() > 1) {
                floors.putIfAbsent(Long.toString(floor), mhz(floor, 1000));
                addChoices(group, dir + "scaling_min_freq", "Minimum clock", Long.toString(floor), floors);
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
            long start = number(get(rows, GPU + "default_pwrlevel"));
            if (!caps.isEmpty() && start >= ceiling && start <= floor && start < count - 1) {
                Map<String, String> wake = new LinkedHashMap<>();
                for (int i = (int) ceiling; i <= floor && i < count - 1 && i < steps.length; i++) {
                    wake.put(Integer.toString(i), mhz(number(steps[i]), 1000000));
                }
                addChoices(group, GPU + "default_pwrlevel", "GPU wake-up clock", Long.toString(start), wake);
            }
            long thermal = number(get(rows, GPU + "thermal_pwrlevel"));
            if (thermal >= 0 && thermal < steps.length) group.info += "\nThermal limit: " + mhz(number(steps[(int)thermal]), 1000000);
            String preempt = get(rows, GPU + "preemption");
            if (preempt.equals("0") || preempt.equals("1")) group.info += "\nGPU preemption: " + (preempt.equals("1") ? "Enabled" : "Disabled");
            Map<String, String> floors = new LinkedHashMap<>();
            if (!caps.isEmpty()) {
                for (int i = (int) ceiling; i < steps.length; i++) {
                    long freq = number(steps[i]);
                    if (freq <= 0 || (i > 0 && freq >= number(steps[i-1]))) { floors.clear(); break; }
                    floors.put(Integer.toString(i), mhz(freq, 1000000));
                }
                addChoices(group, GPU_FLOOR, "Minimum clock", Long.toString(floor), floors);
            }
        }
        numeric(group, GPU + "idle_timer", "GPU idle timeout", get(rows, GPU + "idle_timer"), 20, 500, " ms");
        groups.add(group);
    }

    private static void devfreq(Map<String, String> rows, List<Section> groups) {
        for (String key : rows.keySet()) {
            Matcher m = DEVFREQ.matcher(key);
            if (!m.matches() || !"governor".equals(m.group(2))) continue;
            String dir = "/sys/class/devfreq/" + m.group(1) + "/";
            long cur = number(get(rows, dir + "cur_freq")), min = number(get(rows, dir + "min_freq")), max = number(get(rows, dir + "max_freq"));
            if (cur <= 0 || min < 0 || max <= 0 || min > max) continue;
            String title = m.group(1).endsWith(".ufshc") ? "UFS storage controller" : "GPU devfreq controller";
            Section group = new Section(title, "Current controller clock: " + mhz(cur,1000000) + "\nLimits: "+ mhz(min,1000000)+" to "+mhz(max,1000000));
            Map<String,String> gov = choices(get(rows,dir+"available_governors"));
            gov.remove("userspace");
            addChoices(group,dir+"governor","Frequency governor",get(rows,dir+"governor"),gov);
            Map<String,String> floors = new LinkedHashMap<>(), caps = new LinkedHashMap<>();
            for (String step : words(get(rows,dir+"available_frequencies"))) {
                long f=number(step);
                if(f<=0) continue;
                if (f<=max) floors.put(step,mhz(f,1000000));
                if (f>=min) caps.put(step,mhz(f,1000000));
            }
            if (min == 0 && !floors.isEmpty()) floors.put("0","Driver minimum");
            addChoices(group,dir+"min_freq","Minimum controller clock",Long.toString(min),floors);
            addChoices(group,dir+"max_freq","Maximum controller clock",Long.toString(max),caps);
            if ("simple_ondemand".equals(get(rows,dir+"governor")))
                numeric(group,dir+"polling_interval","Load sampling interval",get(rows,dir+"polling_interval"),20,200," ms");
            groups.add(group);
        }
    }

    private static void scheduler(Map<String, String> rows, List<Section> groups) {
        Section group = new Section("Task scheduling", "CPU utilization hints affect task placement and frequency ramp-up, not a guaranteed clock. Vendor power service may override these values.");
        for (String name : new String[]{"top-app","foreground","background"}) {
            String dir="/dev/cpuctl/"+name+"/cpu.uclamp.";
            String min=get(rows,dir+"min"), max=get(rows,dir+"max");
            double floor=percentage(min), cap=percentage(max);
            if (floor < 0 || cap < floor) continue;
            if (name.equals("background")) {
                Map<String,String> options = named("max","No extra cap","75.00","75%","60.00","60%","50.00","50%");
                options.entrySet().removeIf(x->percentage(x.getKey())<floor);
                if (cap==100 && !max.equals("max")) {options.remove("max");options.put(max,"100%");}
                addChoices(group,dir+"max","Background workload ceiling",max,options);
            } else {
                Map<String,String> options = named("0.00","0%","10.00","10%","20.00","20%","30.00","30%","40.00","40%");
                options.entrySet().removeIf(x->percentage(x.getKey())>cap);
                addChoices(group,dir+"min",name.equals("top-app")?"Visible app performance floor":"Foreground workload floor",min,options);
                addChoices(group,dir+"latency_sensitive",name.equals("top-app")?"Visible app latency hint":"Foreground latency hint", get(rows,dir+"latency_sensitive"), named("0","Default","1","Latency-sensitive"));
            }
        }
        if(!group.controls.isEmpty()) groups.add(group);
    }

    private static double percentage(String value) {
        if(value.equals("max"))return 100;
        if(!value.matches("[0-9]{1,3}([.][0-9]{1,2})?"))return -1;
        double n=Double.parseDouble(value);
        return n<=100?n:-1;
    }

    private static void pressure(Map<String, String> rows, List<Section> groups) {
        StringBuilder text = new StringBuilder("Measured kernel stall time over the most recent 10 seconds (PSI). Refresh during your workload.");
        boolean available = false;
        String cpuload=get(rows,"cpuload");
        if (cpuload.matches("[0-9]{1,3}([.][0-9])?") && percentage(cpuload)>=0) {
            text.append("\nCurrent CPU activity: ").append(cpuload).append("%");
            available=true;
        }
        for (String type : new String[]{"cpu", "memory", "io"}) {
            String stat = get(rows, "psi:" + type);
            if (stat.matches("avg10=[0-9]+[.][0-9]+")) {
                text.append("\n").append(type.toUpperCase(Locale.ROOT)).append(" stalls: ").append(stat.substring(6)).append("%");
                available = true;
            }
        }
        long total = number(get(rows, "mem:MemTotal")), free = number(get(rows, "mem:MemAvailable"));
        if (total > 0 && free >= 0 && free <= total) {
            text.append("\nAvailable RAM: ").append(AndroidTools.bytes(free * 1024)).append(" / ").append(AndroidTools.bytes(total * 1024));
            available = true;
        }
        long swap = number(get(rows, "mem:SwapTotal")), swapFree = number(get(rows, "mem:SwapFree"));
        if (swap > 0 && swapFree >= 0 && swapFree <= swap)
            text.append("\nSwap used: ").append(AndroidTools.bytes((swap - swapFree) * 1024)).append(" / ").append(AndroidTools.bytes(swap * 1024));
        long dirty = number(get(rows, "mem:Dirty")), writeback = number(get(rows, "mem:Writeback"));
        if (dirty >= 0 && writeback >= 0) text.append("\nPending writes: ").append(AndroidTools.bytes((dirty + writeback) * 1024));
        if (available) groups.add(new Section("Measured system pressure", text.toString()));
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
        numeric(group, VM + "vfs_cache_pressure", "Filesystem cache reclaim pressure", get(rows, VM + "vfs_cache_pressure"), 50, 200, "%");
        numeric(group, VM + "compaction_proactiveness", "Memory compaction", get(rows, VM + "compaction_proactiveness"), 0, 50, "");
        if (number(get(rows, VM + "dirty_bytes")) == 0 && number(get(rows, VM + "dirty_background_bytes")) == 0) {
            long background = number(get(rows, VM + "dirty_background_ratio"));
            long dirty = number(get(rows, VM + "dirty_ratio"));
            if (background > 0 && dirty > background) {
                numeric(group, VM + "dirty_background_ratio", "Background writeback threshold", Long.toString(background), 1, Math.min(30, dirty - 1), "%");
                numeric(group, VM + "dirty_ratio", "Foreground writeback threshold", Long.toString(dirty), background + 1, 40, "%");
            }
        }
        numeric(group, VM + "dirty_writeback_centisecs", "Writeback interval", get(rows, VM + "dirty_writeback_centisecs"), 100, 3000, " cs");
        numeric(group, VM + "dirty_expire_centisecs", "Dirty data expiry", get(rows, VM + "dirty_expire_centisecs"), 500, 3000, " cs");
        numeric(group, VM + "watermark_scale_factor", "Proactive memory reserve", get(rows, VM + "watermark_scale_factor"), 10, 100, " / 10000");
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
            else if (match.group(2).equals("nr_requests"))
                numeric(group, row.getKey(), "I/O queue depth - " + dev, value, 16, 512, "");
            else if (match.group(2).equals("rq_affinity"))
                addChoices(group,row.getKey(),"I/O completion affinity - "+dev,value,named("0","Any CPU","1","Request CPU group","2","Request CPU"));
            else if (match.group(2).equals("nomerges"))
                addChoices(group,row.getKey(),"I/O request merging - "+dev,value,named("0","Merge normally","1","Simple merging only","2","No merging"));
            else if (match.group(2).equals("io_poll"))
                addChoices(group,row.getKey(),"I/O polling support - "+dev,value,named("0","Disabled","1","Enabled"));
            else numeric(group, row.getKey(), "File read-ahead · " + dev, value, 0, 4096, " KiB");
        }
        if (!group.controls.isEmpty()) groups.add(group);
    }

    private static void network(Map<String, String> rows, List<Section> groups) {
        Section group = new Section("TCP networking", "Global kernel TCP parameters. Existing sockets may retain their previous settings.");
        addChoices(group, NET + "tcp_congestion_control", "Congestion control",
                get(rows, NET + "tcp_congestion_control"), choices(get(rows, NET + "tcp_available_congestion_control")));
        addChoices(group, NET + "tcp_slow_start_after_idle", "Slow start after idle",
                get(rows, NET + "tcp_slow_start_after_idle"), named("0", "Off", "1", "On"));
        addChoices(group, NET + "tcp_ecn", "Explicit congestion notification",
                get(rows, NET + "tcp_ecn"), named("0", "Off", "1", "Request and accept ECN", "2", "Accept incoming ECN"));
        addChoices(group, NET + "tcp_mtu_probing", "Path MTU recovery", get(rows, NET + "tcp_mtu_probing"),
                named("0", "Disabled", "1", "Recover on MTU failure", "2", "Always probe"));
        // Only offer the client flag for configurations with no existing server flags.
        addChoices(group, NET + "tcp_fastopen", "TCP Fast Open client", get(rows, NET + "tcp_fastopen"),
                named("0", "Disabled", "1", "Client enabled"));
        addChoices(group, NET + "tcp_notsent_lowat", "Unsent TCP queue limit", get(rows, NET + "tcp_notsent_lowat"),
                named("4294967295", "Kernel default (unlimited)", "262144", "256 KiB", "131072", "128 KiB", "65536", "64 KiB"));
        numeric(group, NET + "tcp_limit_output_bytes", "TCP device queue cap", get(rows, NET + "tcp_limit_output_bytes"), 131072, 2097152, " bytes");
        addChoices(group,NET+"tcp_autocorking","Coalesce small TCP writes",get(rows,NET+"tcp_autocorking"),named("0","Disabled","1","Enabled"));
        if (!group.controls.isEmpty()) groups.add(group);
    }

    private static void battery(Map<String, String> rows, List<Section> groups) {
        String status = get(rows, BAT + "status");
        if (status.isEmpty()) return;
        String info = status + " | " + get(rows, BAT + "capacity") + "%";
        long temp = number(get(rows, BAT + "temp"));
        if (temp >= 0 && temp < 1000) info += " | " + temp / 10d + " C";
        info += "\nHealth: " + get(rows, BAT + "health");
        long cycles = number(get(rows, BAT + "cycle_count"));
        if (cycles >= 0) info += " | Cycles: " + cycles;
        long full = number(get(rows, BAT + "charge_full")), design = number(get(rows, BAT + "charge_full_design"));
        if (full > 0 && design > 0) info += "\nReported full capacity: " + full / 1000 + " / " + design / 1000 + " mAh";
        String current = get(rows, BAT + "current_now");
        if (current.matches("-?[0-9]{1,12}")) info += "\nBattery current: " + Long.parseLong(current) / 1000 + " mA (driver sign)";
        String start = get(rows, BAT + "charge_control_start_threshold"), end = get(rows, BAT + "charge_control_end_threshold");
        if (!start.isEmpty() && !end.isEmpty()) info += "\nReported charge thresholds: " + start + "-" + end + "%";
        if (isRedMagic(rows)) info += "\nUse the phone's native charging protection and separation settings for automatic charging limits.";
        Section group = new Section("Battery and charging", info);
        if (isRedMagic(rows))
            addChoices(group, CHARGE, "Battery charging permission", get(rows, CHARGE), named("1", "Enabled", "0", "Paused"));
        if (!get(rows, "model").equals("NX809J")) {
            long min = number(start), max = number(end);
            if (min >= 0 && max > min && max <= 100) {
                numeric(group, BAT + "charge_control_start_threshold", "Resume charging below", start, 0, max - 1, "%");
                numeric(group, BAT + "charge_control_end_threshold", "Stop charging at", end, min + 1, 100, "%");
            }
        }
        groups.add(group);
    }

    private static void cooling(Map<String, String> rows, List<Section> groups) {
        long cpu = -1, gpu = -1, skin = -1;
        for (Map.Entry<String, String> row : rows.entrySet()) {
            if (!row.getKey().startsWith("temp:")) continue;
            long temp = number(row.getValue());
            if (temp < 1000 || temp > 125000) continue;
            String key = row.getKey();
            if (key.startsWith("temp:cpu")) cpu = Math.max(cpu, temp);
            else if (key.startsWith("temp:gpu")) gpu = Math.max(gpu, temp);
            else if (key.equals("temp:skin")) skin = Math.max(skin, temp);
        }
        String info = "Thermal protections remain enabled.";
        if (cpu >= 0) info += "\nCPU peak sensor: " + cpu / 1000d + " C";
        if (gpu >= 0) info += "\nGPU peak sensor: " + gpu / 1000d + " C";
        if (skin >= 0) info += "\nSkin sensor: " + skin / 1000d + " C";
        Section group = new Section("Cooling", info);
        if (isRedMagic(rows)) {
            long level = number(get(rows, FAN + "fan_speed_level"));
            String enabled = get(rows, FAN + "fan_enable");
            group.info += "\nFan: " + (enabled.equals("1") ? "Enabled" : "Disabled") + " | Driver speed count: " + get(rows, FAN + "fan_speed_count") + " | Level: " + level;
            if (get(rows, "model").equals("NX809J") && enabled.equals("1") && level >= 1 && level <= 4)
                addChoices(group, FAN + "fan_speed_level", "Fan level (when enabled)", Long.toString(level), named("1", "Level 1", "2", "Level 2", "3", "Level 3", "4", "Level 4"));
        }
        if (cpu >= 0 || gpu >= 0 || isRedMagic(rows) || !group.controls.isEmpty()) groups.add(group);
    }

    private static void touch(Map<String, String> rows, List<Section> groups) {
        if (!isRedMagic(rows)) return;
        Section group = new Section("RedMagic touch tuning", "Vendor driver levels, not guaranteed Hz or sensitivity percentages. Game Space can replace these settings.");
        addChoices(group, TOUCH + "touch_high_perf_en", "High performance touch", get(rows, TOUCH + "touch_high_perf_en"), named("0", "Off", "1", "On"));
        if (get(rows, "model").equals("NX809J")) {
            addChoices(group, TOUCH + "tp_report_rate", "Touch report mode", get(rows, TOUCH + "tp_report_rate"), named("0", "Mode 0", "1", "Mode 1", "2", "Mode 2"));
            String[] keys = {"follow_hand_level", "sensibility", "stability_level", "rotation_limit_level"};
            String[] labels = {"Touch tracking", "Touch sensitivity", "Touch stability", "Rotation filtering"};
            for (int i = 0; i < keys.length; i++)
                addChoices(group, TOUCH + keys[i], labels[i], get(rows, TOUCH + keys[i]), named("1", "Level 1", "2", "Level 2", "Level 3"));
        } else {
            // Different firmware: report levels without guessing the vendor's accepted enum values.
            group.info += "\nReport mode: " + get(rows, TOUCH + "tp_report_rate")
                    + " | Tracking: " + get(rows, TOUCH + "follow_hand_level")
                    + " | Sensitivity: " + get(rows, TOUCH + "sensibility")
                    + " | Stability: " + get(rows, TOUCH + "stability_level");
        }
        if (!group.controls.isEmpty()) groups.add(group);
    }

    private static boolean isRedMagic(Map<String, String> rows) {
        String model = get(rows, "model");
        return model.equals("NX809J") || model.equals("NX819J");
    }

    private static Map<String, String> named(String... values) {
        Map<String, String> map = new LinkedHashMap<>();
        for (int i = 0; i < values.length; i += 2) map.put(values[i], values[i + 1]);
        return map;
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
        return key.equals(SWAP) || key.equals(CLUSTER) || key.equals(GPU_CAP) || key.equals(GPU_FLOOR)
                || key.equals(GPU + "idle_timer") || key.equals(GPU + "default_pwrlevel") || QUEUE.matcher(key).matches()
                || (DEVFREQ.matcher(key).matches() && !key.endsWith("cur_freq") && !key.contains("/available_"))
                || SCHED.matcher(key).matches()
                || key.matches(CPU + "policy[0-9]+/(scaling_(governor|max_freq|min_freq)|boost|energy_performance_preference)")
                || key.matches(VM + "(vfs_cache_pressure|dirty_background_ratio|dirty_ratio|dirty_writeback_centisecs|dirty_expire_centisecs|compaction_proactiveness|watermark_scale_factor)")
                || key.matches(NET + "(tcp_congestion_control|tcp_slow_start_after_idle|tcp_ecn|tcp_mtu_probing|tcp_fastopen|tcp_notsent_lowat|tcp_limit_output_bytes|tcp_autocorking)")
                || key.matches(BAT + "charge_control_(start|end)_threshold")
                || key.equals(FAN + "fan_speed_level") || key.equals(CHARGE)
                || key.matches(TOUCH + "(tp_report_rate|touch_high_perf_en|follow_hand_level|sensibility|stability_level|rotation_limit_level)");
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
                    && options.isEmpty();
        }

        String format(String text) {
            String option = options.get(text);
            if (option != null) return option;
            if ((key.endsWith("/scaling_max_freq") || key.endsWith("/scaling_min_freq")) && number(text) > 0) return mhz(number(text), 1000);
            return text + unit;
        }
    }
}
