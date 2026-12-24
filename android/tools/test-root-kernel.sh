#!/usr/bin/env bash
# Pure JVM tests; no root, no live writes.
set -euo pipefail
cd "$(dirname "$0")/.."
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
cp app/src/main/java/com/vyperia/optimizer/{RootKernel,RootProfiles}.java "$tmp/"
cat > "$tmp/Stubs.java" <<'JAVA'
package com.vyperia.optimizer;
final class OptimizerShell {
    static final class Result {int code; String text;}
    static String response, command;
    static int exit;
    static Result runFor(int t,String... args){
        if(response==null) throw new AssertionError("Unexpected shell");
        command=args[args.length-1]; Result z=new Result();z.code=exit;z.text=response;return z;
    }
}
final class PackageRules {static boolean valid(String p){return false;}}
final class AndroidTools { static String bytes(long x){return ""+x;} }
JAVA
cat > "$tmp/RootTests.java" <<'JAVA'
package com.vyperia.optimizer;
final class RootTests {
  static int checks;
  static void check(boolean ok,String name){if(!ok)throw new AssertionError(name);checks++;}
  static String row (String key,String value,boolean writable) {
      return key+"\t"+value+"\n"+(writable?"write:"+key+"\t1\n":"");
  }
  public static void main(String[] args) {
    String cpu="/sys/devices/system/cpu/cpufreq/policy6/", net="/proc/sys/net/ipv4/", vm="/proc/sys/vm/", touch="/proc/touchscreen/";
    String prefix="boot\t12345678-1234-1234-1234-123456789abc\n";
    String model="model\tNX819J\n";
    String fixture=prefix+model
      +row(cpu+"related_cpus","6 7",false)
      +row(cpu+"scaling_available_frequencies","480000 600000 1000000 1500000",false)
      +row(cpu+"scaling_min_freq","480000",true)
      +row(cpu+"scaling_max_freq","1000000",true)
      +row(cpu+"cpuinfo_min_freq","480000",false)
      +row(cpu+"cpuinfo_max_freq","1500000",false)
      +row(cpu+"boost","1",true)
      +row(cpu+"scaling_boost_frequencies","1550000",false)
      +row(net+"tcp_mtu_probing","1",true)
      +row(net+"tcp_notsent_lowat","4294967295",true)
      +row(net+"tcp_fastopen","3",true)
      +row(vm+"watermark_scale_factor","30",true)
      +row(vm+"dirty_expire_centisecs","3000",false)
      +row(touch+"touch_high_perf_en","0",true)
      +row(touch+"tp_report_rate","1",true)
      +row("psi:cpu","avg10=4.25",false)
      +row("mem:MemTotal","100000",false)
      +row("mem:MemAvailable","50000",false);
    RootKernel.Snapshot s=RootKernel.parse(fixture);
    check(s.find(cpu+"boost").supports("0"),"Advertised boost");
    check(!s.find(cpu+"boost").supports("5"),"Reject arbitrary boost");
    check(s.find(cpu+"scaling_max_freq").supports("1500000"),"Advertised maximum");
    check(!s.find(cpu+"scaling_max_freq").supports("1100000"),"Reject unadvertised maximum");
    check(s.find(net+"tcp_mtu_probing").supports("2"),"MTU probing");
    check(s.find(net+"tcp_notsent_lowat").supports("4294967295"),"Restore unsigned default");
    check(s.find(net+"tcp_fastopen")==null,"Do not override server flags");
    check(s.find(vm+"watermark_scale_factor").supports("50"),"Memory reserve");
    check(!s.find(vm+"watermark_scale_factor").supports("9999"),"Bound reclaim");
    check(s.find(vm+"dirty_expire_centisecs")==null,"Read-only hidden");
    check(s.find(touch+"touch_high_perf_en").supports("1"),"NX819J touch boost");
    check(s.find(touch+"tp_report_rate")==null,"Unknown enum only read");
    check(s.groups.get(0).info.contains("4.25%"),"PSI telemetry");
    check(RootKernel.parse(fixture.replace("NX819J","other")).find(touch+"touch_high_perf_en")==null,"Unknown vendor hidden");
    check(RootKernel.parse(fixture.replace("1550000","")).find(cpu+"boost")==null,"No boost steps hidden");
    String gpu="/sys/class/kgsl/kgsl-3d0/", ufs="/sys/class/devfreq/1d84000.ufshc/", top="/dev/cpuctl/top-app/cpu.uclamp.", bg="/dev/cpuctl/background/cpu.uclamp.";
    String extra=prefix+model
      +row(gpu+"gpu_model","Adreno",false)+row(gpu+"gpu_available_frequencies","1000000000 800000000 600000000 200000000",false)
      +row(gpu+"num_pwrlevels","4",false)+row(gpu+"max_pwrlevel","1",true)+row(gpu+"min_pwrlevel","3",true)
      +row(gpu+"default_pwrlevel","2",true)+row(gpu+"thermal_pwrlevel","2",true)
      +row(ufs+"governor","simple_ondemand",true)+row(ufs+"available_governors","userspace performance simple_ondemand",false)
      +row(ufs+"cur_freq","100000000",false)+row(ufs+"min_freq","100000000",true)+row(ufs+"max_freq","450000000",true)
      +row(ufs+"available_frequencies","100000000 450000000",false)+row(ufs+"polling_interval","60",true)
      +row(top+"min","0.00",true)+row(top+"max","20.00",true)+row(top+"latency_sensitive","0",true)
      +row(bg+"min","0.00",true)+row(bg+"max","max",true)
      +row("cpuload","15.5",false)
      +row("/sys/class/block/sda/queue/rq_affinity","1",true)
      +row(net+"tcp_autocorking","1",true);
    RootKernel.Snapshot newer=RootKernel.parse(extra);
    check(newer.find(gpu+"default_pwrlevel").supports("1"),"Advertised wake power level");
    check(!newer.find(gpu+"default_pwrlevel").supports("0"),"Wake clock respects ceiling");
    check(!newer.find(gpu+"default_pwrlevel").supports("3"),"Exclude driver terminal index");
    check(newer.find(gpu+"thermal_pwrlevel")==null,"Never alter thermal limit");
    check(newer.find(ufs+"governor").supports("performance"),"Controller governor");
    check(!newer.find(ufs+"governor").supports("userspace"),"No manual clock governor");
    check(newer.find(ufs+"min_freq").supports("450000000"),"Advertised controller clock");
    check(!newer.find(ufs+"min_freq").supports("200000000"),"Reject unadvertised controller clock");
    check(newer.find(top+"min").supports("10.00"),"Foreground clamp");
    check(!newer.find(top+"min").supports("30.00"),"Respect existing ceiling");
    check(newer.find(bg+"max").supports("max"),"Restore unrestricted group");
    check(newer.find("/sys/class/block/sda/queue/rq_affinity").supports("2"),"Storage affinity");
    check(newer.find(net+"tcp_autocorking").supports("0"),"TCP write coalescing");
    check(newer.groups.get(0).info.contains("15.5%"),"Real sampled CPU activity");
    // Root write/readback mock: no real shell, verifies canonical decimal and stale-state guards.
    OptimizerShell.response="10.00";RootKernel.write(newer,newer.find(top+"min"),"10.00");
    check(OptimizerShell.command.contains("exit 73") && OptimizerShell.command.contains("exit 74"),"Boot and previous value compare");
    check(OptimizerShell.command.contains("printf '%s") && OptimizerShell.command.contains("'10.00'"),"Canonical cgroup write");
    OptimizerShell.response="0.00";
    try {RootKernel.write(newer,newer.find(top+"min"),"10.00");throw new AssertionError("Mismatched readback accepted");}catch(IllegalStateException expected){checks++;}
    try {RootKernel.write(newer,newer.find(top+"min"),"99.00");throw new AssertionError("Unsupported write accepted");}catch(IllegalArgumentException expected){checks++;}
    OptimizerShell.exit=74;
    try {RootKernel.write(newer,newer.find(top+"min"),"10.00");throw new AssertionError("Stale value accepted");}catch(IllegalStateException expected){checks++;}
    var plans=RootProfiles.plan(newer,null,RootProfiles.Profile.LOW_LATENCY);
    check(!plans.isEmpty(),"Hardware-aware preset produces candidates");
    check(plans.stream().allMatch(step->newer.find(step.key).supports(step.target)),"Only supported targets");
    check(plans.stream().noneMatch(step->step.key.endsWith("thermal_pwrlevel")||step.target.equals("performance")),"No thermal or all-max changes");
    check(RootProfiles.plan(newer,"Nonexistent",RootProfiles.Profile.BALANCED).isEmpty(),"Section scope");
    var storage=RootProfiles.plan(newer,"UFS storage controller",RootProfiles.Profile.THROUGHPUT);
    check(storage.stream().anyMatch(step->step.key.endsWith("min_freq")),"UFS throughput profile");
    check(storage.stream().allMatch(step->step.section.equals("UFS storage controller")),"Only selected section");
    final var events=new java.util.ArrayList<String>();
    final var selected=plans.subList(0,Math.min(2,plans.size()));
    try {
      RootProfiles.execute(selected,new RootProfiles.Backend() {
        public void stage(RootProfiles.Step step){events.add("stage:"+step.key);}
        public void apply(RootProfiles.Step step){events.add("write:"+step.key);if(step==selected.get(selected.size()-1))throw new IllegalStateException("mismatch");}
        public void finish(java.util.List<RootProfiles.Step> steps){throw new AssertionError();}
        public void rollback(RootProfiles.Step step){events.add("rollback:"+step.key);}
      });throw new AssertionError("Transaction accepted failed write");
    } catch(Exception e) {check(e.getMessage().contains("earlier settings restored"),"Rollback reports success");}
    check(events.get(events.size()-1).equals("rollback:"+selected.get(0).key),"Reverse rollback");
    check(events.stream().filter(event->event.startsWith("rollback:")).count()==selected.size(),"Attempted failed write rolls back too");
    try {
      RootProfiles.execute(selected,new RootProfiles.Backend() {
        public void stage(RootProfiles.Step step){}
        public void apply(RootProfiles.Step step){throw new IllegalStateException("denied");}
        public void finish(java.util.List<RootProfiles.Step> steps){throw new AssertionError();}
        public void rollback(RootProfiles.Step step){throw new IllegalStateException("root lost");}
      });throw new AssertionError("Transaction accepted failed rollback");
    } catch(Exception e) {check(e.getMessage().contains("Recovery backups kept"),"Rollback failure retains recovery warning");}
    System.out.println("PASS: "+checks+" root kernel assertions");
  }
}
JAVA
javac -encoding UTF-8 -d "$tmp/classes" "$tmp/"*.java
java -cp "$tmp/classes" com.vyperia.optimizer.RootTests
