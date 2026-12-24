package com.vyperia.optimizer;
import java.util.ArrayList;
import java.util.List;

final class RootProfiles {
    enum Profile {
        LOW_LATENCY("Gaming / low latency", "Favor interactive response; more power and heat are possible."),
        BALANCED("Balanced", "Favor automatic driver policies; not a factory reset."),
        SUSTAINED("Sustained / efficiency", "Reduce idle power and background competition; throughput can decrease."),
        THROUGHPUT("Storage / transfer throughput", "Favor I/O and transfers; may increase battery use.");
        final String label, description;
        Profile(String label, String description) { this.label=label; this.description=description; }
    }

    static final class Step {
        final String section, key, before, target, label, preview;
        Step(String section, RootKernel.Control c, String target) {
            this.section=section; key=c.key; before=c.value; this.target=target;
            label=c.label; preview=section+" / "+label+"\n"+c.format(before)+" -> "+c.format(target);
        }
    }

    static List<Step> plan(RootKernel.Snapshot snapshot, String section, Profile profile) {
        List<Step> result=new ArrayList<>();
        for(RootKernel.Section group:snapshot.groups) {
            if(section!=null&&!section.equals(group.title)) continue;
            for(RootKernel.Control c:group.controls) {
                String target=target(c,profile);
                if(target!=null&&!target.equals(c.value)&&c.supports(target)) result.add(new Step(group.title,c,target));
            }
        }
        return result;
    }

    private static String target(RootKernel.Control c, Profile profile) {
        String k=c.key;
        boolean gaming=profile==Profile.LOW_LATENCY, efficiency=profile==Profile.SUSTAINED;
        boolean throughput=profile==Profile.THROUGHPUT;
        if(k.endsWith("/scaling_governor") && !throughput)
            return c.supports("walt")?"walt":c.supports("schedutil")?"schedutil":null;
        if(k.endsWith("/energy_performance_preference") && !throughput)
            return gaming?"balance_performance":efficiency?"balance_power":"default";
        if(k.endsWith("/default_pwrlevel") && !throughput) {
            List<String> levels=new ArrayList<>(c.options.keySet());
            if(levels.size()<2)return null;
            return levels.get(gaming?Math.max(1,levels.size()/2):efficiency?levels.size()-1:levels.size()*3/4);
        }
        if(k.endsWith("/idle_timer") && !throughput) return gaming?"120":efficiency?"50":"80";
        if(k.contains("/devfreq/") && k.endsWith("/governor")) return "simple_ondemand";
        if(k.contains("/devfreq/") && k.endsWith("/polling_interval"))return throughput?"40":gaming?"40":efficiency?"100":"60";
        if(k.contains("/devfreq/") && k.endsWith("/min_freq") && throughput && k.contains(".ufshc/")) {
            String top=null;
            for(String value:c.options.keySet()) if(top==null||Long.parseLong(value)>Long.parseLong(top))top=value;
            return top;
        }
        if(k.endsWith("/cpu.uclamp.min")&&!throughput)
            return gaming?(k.contains("/top-app/")?"30.00":"10.00"):"0.00";
        if(k.endsWith("/cpu.uclamp.latency_sensitive")&&!throughput) return gaming?"1":"0";
        if(k.endsWith("/cpu.uclamp.max")&&!throughput) return efficiency?"60.00":"max";
        if(k.equals(RootKernel.CLUSTER)) return throughput?null:"0";
        if(k.endsWith("/compaction_proactiveness")&&!throughput) return efficiency?"10":"20";
        if(k.endsWith("/watermark_scale_factor")&&!throughput) return gaming?"50":"30";
        if(k.endsWith("/vfs_cache_pressure")&&!throughput) return "100";
        if(k.endsWith("/read_ahead_kb")) return throughput?"1024":gaming?"256":"512";
        if(k.endsWith("/rq_affinity")&&!throughput) return gaming?"2":"1";
        if(k.endsWith("/nomerges")) return "0";
        if(k.endsWith("/tcp_congestion_control")&&throughput) return "bbr";
        if(k.endsWith("/tcp_mtu_probing"))return "1";
        if(k.endsWith("/tcp_autocorking"))return gaming?"0":"1";
        if(k.endsWith("/tcp_notsent_lowat"))return gaming?"262144":"4294967295";
        if(k.endsWith("/tcp_limit_output_bytes")&&gaming) return "262144";
        if(k.endsWith("/touch_high_perf_en")&&!throughput)return gaming?"1":"0";
        if(k.endsWith("/fan_speed_level")&&gaming)return "3";
        if(k.endsWith("/charge_control_end_threshold")&&efficiency)return "80";
        return null;
    }

    interface Backend {
        void stage(Step step) throws Exception;
        void apply(Step step) throws Exception;
        void finish(List<Step> steps) throws Exception;
        void rollback(Step step) throws Exception;
    }

    static void execute(List<Step> selected, Backend backend) throws Exception {
        List<Step> attempted=new ArrayList<>();
        try {
            for(Step step:selected) {
                attempted.add(step);
                backend.stage(step);
                backend.apply(step);
            }
            backend.finish(selected);
        } catch(Exception failure) {
            List<String> failed=new ArrayList<>();
            for(int i=attempted.size()-1;i>=0;i--) {
                Step s=attempted.get(i);
                try { backend.rollback(s); }catch(Exception e) { failed.add(s.label); }
            }
            if(failed.isEmpty()) throw new IllegalStateException("Preset stopped; earlier settings restored. "+failure.getMessage(),failure);
            throw new IllegalStateException("Preset stopped; rollback could not verify: "+String.join(", ",failed)+". Recovery backups kept. "+failure.getMessage(),failure);
        }
    }
}
