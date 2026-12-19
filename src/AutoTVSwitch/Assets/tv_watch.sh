# AutoTVSwitch: watches the TV state over a single persistent ADB shell (both awake and standby).
# Reports state changes immediately via logcat (<0.5 s) and uses low-frequency dumpsys checks
# as a fallback/heartbeat (every 5 s while awake, every 10 s in standby).
# Arg: <input-id suffix, e.g. HW2>.
inp=${1:-HW2}; last=""; n=0; seen=""
E=/data/local/tmp/atvswitch_event
PAUSE=/data/local/tmp/atvswitch_pause
rm -f "$E" "$E.tmp"
# Terminate any leftovers from an earlier connection (e.g. after a PC crash); only one watcher may run.
for p in $(pgrep -f atvswitch_watch.sh); do [ "$p" != "$$" ] && [ "$p" != "$PPID" ] && kill "$p" 2>/dev/null; done
pkill -f "HdmiInputService:I" 2>/dev/null

# All launcher (HOME) activities as pkg/full.Class: once one is in front, HDMI counts as left.
homes=$(cmd package query-activities --brief -a android.intent.action.MAIN -c android.intent.category.HOME 2>/dev/null | grep / |
  while read -r a; do p=${a%%/*}; k=${a#*/}; case $k in .*) k=$p$k ;; esac; echo "$p/$k"; done)
athome() { f=$(dumpsys window 2>/dev/null | grep -m1 mCurrentFocus); for h in $homes; do case "$f" in *"$h"*) return 0 ;; esac; done; return 1; }

# Polling alone is slow: after Home the HDMI session can linger for ~9 s, and a new session only appears
# in dumpsys after ~1-2 s. System logs report HOME (~0.1 s), HDMI session (~0.4 s), sleep, and wake immediately.
since=$(date +'%m-%d %H:%M:%S.%N' | cut -c1-18)
logcat -T "$since" -v brief -s HdmiInputService:I ActivityTaskManager:I PowerManagerService:I 2>/dev/null | while read -r l; do
  case "$l" in
    *"cat=[android.intent.category.HOME]"*) e=home; s="STATE Awake 0 home" ;;
    *"HdmiSession [sessionToken] :["*"/$inp]"*) e=hdmi; s="STATE Awake 1 hdmi" ;;
    *"HdmiSession [sessionToken] :["*) e=home; s="STATE Awake 0 other" ;;     # another HDMI input
    *"Going to sleep"*) e=sleep; s="STATE Asleep 0 sleep" ;;
    *"Waking up"*) e=wake; s="STATE Awake 0 wake" ;;
    *) continue ;;
  esac
  echo "$e $(cut -d' ' -f1 /proc/uptime)" > "$E.tmp" && mv -f "$E.tmp" "$E"
  echo "$s" || exit 0
done &
LP=$!
# When the PC side ends (app exit, crash, or network drop), adbd ends this script but not the
# background log reader. This guard terminates it as soon as the main script exits.
( while kill -0 $$ 2>/dev/null; do sleep 3; done; kill "$LP" 2>/dev/null; pkill -f "HdmiInputService:I" 2>/dev/null ) >/dev/null 2>&1 &
trap 'kill "$LP" 2>/dev/null; pkill -f "HdmiInputService:I" 2>/dev/null; rm -f "$E" "$E.tmp"' EXIT

while true; do
  # DLG menu running (atvswitch_dlg.sh): skip dumpsys queries, only emit heartbeats; stale pause files expire after 2 min.
  if [ -f "$PAUSE" ] && [ -n "$(find "$PAUSE" -mmin -2 2>/dev/null)" ]; then
    if [ $n -ge 4 ]; then
      if [ -n "$last" ]; then echo "$last" || exit 0; else echo "HEARTBEAT" || exit 0; fi
      n=0
    fi
    n=$((n+1)); sleep 1.5; continue
  fi
  # Log reader exited (e.g. log service restarted): exit so the PC starts a fresh watcher.
  kill -0 "$LP" 2>/dev/null || exit 0
  w=$(dumpsys power 2>/dev/null | grep -m1 -oE 'mWakefulness=[A-Za-z]+' | cut -d= -f2)
  # Empty response (system busy): unknown, never report as standby.
  if [ -z "$w" ]; then n=$((n+1)); sleep 1.5; continue; fi
  c=0
  [ "$w" = Awake ] && c=$(dumpsys tv_input 2>/dev/null | grep -cE "inputId: .*/$inp\$")
  [ "$c" != 0 ] && athome && c=0
  # Latest log event wins until the slower dumpsys query agrees with it.
  ev=$(cat "$E" 2>/dev/null)
  if [ -n "$ev" ] && [ "$ev" != "$seen" ]; then
    up=$(cut -d' ' -f1 /proc/uptime)
    case "$ev" in
      home*) if [ "$c" = 0 ]; then seen=$ev; else c=0; fi ;;
      hdmi*) t=${ev#hdmi }
             if [ "$c" != 0 ] || [ "$w" != Awake ] || [ -z "$t" ] || [ $(( ${up%.*} - ${t%.*} )) -gt 10 ]; then seen=$ev; else c=1; fi ;;
      sleep*) t=${ev#sleep }
              if [ "$w" != Awake ] || [ -z "$t" ] || [ $(( ${up%.*} - ${t%.*} )) -gt 10 ]; then seen=$ev; else w=Asleep; c=0; fi ;;
      wake*) seen=$ev ;;
    esac
  fi
  s="STATE $w $c"
  if [ "$s" != "$last" ] || [ $n -ge 1 ]; then echo "$s" || exit 0; last="$s"; n=0; fi
  n=$((n+1))
  if [ "$w" = Awake ]; then sleep 5; else sleep 10; fi
done
