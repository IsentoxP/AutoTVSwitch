# AutoTVSwitch: toggles DLG (Dual Line Gate) on/off for the PC HDMI input (Fire OS / MediaTek TVs).
# Args: on|off <picture-menu-index> <dlg-index> <input-id suffix, e.g. HW2>
# Keys are injected through a virtual USB HID keyboard (Android "hid" tool, single JVM start running
# in parallel while opening the menu) because each "input keyevent" invocation takes ~1-3 s.
# Note: toybox grep requires grep -E for + and |.
want=$1; pidx=${2:-2}; didx=${3:-9}; inp=${4:-HW2}
target=On
[ "$want" = off ] && target=Off
T=/data/local/tmp
L=$T/atvswitch_dlg_log
R=$T/atvswitch_dlg_result
PAUSE=$T/atvswitch_pause
LP=""

PAT='renderTable panelInfo .*DLG [01]|successfully set : DLG : [A-Za-z]+|apply DLG\[[^]]*\]\((true|false)\)'
norm() { case "$1" in *"DLG 1"|*": On"|*"(true)") echo On ;; *"DLG 0"|*": Off"|*"(false)") echo Off ;; *) echo "" ;; esac; }
dlglog() { if [ -n "$1" ]; then logcat -d -T "$1" -s DispService:I MTSPQ-OEMService:I MTK_PqService:I 2>/dev/null; else logcat -d -s DispService:I MTSPQ-OEMService:I MTK_PqService:I 2>/dev/null; fi | grep -oE "$PAT" | tail -1; }
focus() { dumpsys window 2>/dev/null | grep -m1 mCurrentFocus; }

# 1) Check last known applied state (the TV logs DLG whenever the input is entered or toggled).
last=$(norm "$(dlglog)")
if [ "$last" = "$target" ]; then echo "RESULT ok $want changed=0 known"; exit 0; fi

# Pause watcher dumpsys queries while navigating the menu so they do not compete for TV CPU.
touch "$PAUSE"
trap '[ -n "$LP" ] && kill "$LP" 2>/dev/null; rm -f "$PAUSE" "$L" "$R"' EXIT

# DLG is only available on the active HDMI input: never open settings anywhere else.
if [ "$(dumpsys tv_input 2>/dev/null | grep -cE "inputId: .*/$inp\$")" = 0 ]; then echo "RESULT error not-on-hdmi"; exit 1; fi

# 2) Virtual keyboard: write HID JSON events to stdout, piped into "hid -".
rm -f "$R"
# HID usages: 82 Up, 81 Down, 40 Enter, 41 Escape
keys() { for k in "$@"; do
  echo "{\"id\":7,\"command\":\"report\",\"report\":[0,0,$k,0,0,0,0,0]}"
  echo '{"id":7,"command":"delay","duration":30}'
  echo '{"id":7,"command":"report","report":[0,0,0,0,0,0,0,0]}'
  echo '{"id":7,"command":"delay","duration":50}'
done; }
# Inject one key (down+up) directly into the input binder service (no JVM startup).
# Parcel format matches Android 11 KeyEvent (id, device -1, source keyboard, display -1, ...).
inj() { now=$(cut -d" " -f1 /proc/uptime | tr -d .)0
  for a in 0 1; do service call input 8 i32 1 i32 2 i32 0 i32 -1 i32 257 i32 -1 i32 -1 i32 $a i32 $1 i32 0 i32 0 i32 0 i32 0 i64 $now i64 $now i32 -1 i32 2 >/dev/null 2>&1; done; }
rep() { i=0; s=""; while [ $i -lt $2 ]; do s="$s $1"; i=$((i+1)); done; echo $s; }
seen() { grep -oE "$PAT" "$L" 2>/dev/null | wc -l; }
check() {   # $1 = number of DLG log lines seen before toggling
  j=0; while [ $j -lt 60 ]; do
    if [ "$(seen)" -gt "$1" ]; then sleep 0.15; norm "$(grep -oE "$PAT" "$L" | tail -1)"; return; fi
    sleep 0.1; j=$((j+1))
  done; echo ""
}

drive() {
  echo '{"id":7,"command":"register","name":"AutoTVSwitch Keys","vid":6353,"pid":40961,"bus":"usb","descriptor":[5,1,9,6,161,1,5,7,25,224,41,231,21,0,37,1,117,1,149,8,129,2,149,1,117,8,129,1,149,6,117,8,21,0,37,101,5,7,25,0,41,101,129,0,192]}'
  # If quick settings is already open, close it first so KEYCODE_SETTINGS opens it cleanly.
  if focus | grep -q quicksettings; then keys 41; sleep 0.5; fi
  inj 176   # KEYCODE_SETTINGS
  i=0; while [ $i -lt 40 ]; do focus | grep -q quicksettings && break; sleep 0.05; i=$((i+1)); done
  if [ $i -ge 40 ]; then   # fallback: slower documented keyevent command
    input keyevent KEYCODE_SETTINGS >/dev/null 2>&1
    i=0; while [ $i -lt 40 ]; do focus | grep -q quicksettings && break; sleep 0.1; i=$((i+1)); done
    [ $i -ge 40 ] && { echo "error menu-not-open" > "$R"; return; }
  fi
  # Wait until the virtual HID keyboard appears in /dev/input.
  i=0; while [ $i -lt 60 ]; do [ "$(ls /dev/input | wc -l)" -gt "$NDEV" ] && break; sleep 0.05; i=$((i+1)); done
  sleep 0.25
  keys $(rep 82 6) $(rep 81 $pidx) 40
  echo '{"id":7,"command":"delay","duration":1100}'
  keys $(rep 81 $didx) 40
  r=$(check 0)
  if [ -n "$r" ] && [ "$r" != "$target" ]; then
    # Menu was already in the desired state so the first press toggled it the wrong way: toggle back.
    n0=$(seen); keys 40; r=$(check $n0)
  fi
  echo "$r" > "$R"
  # Report success immediately over fd 3 while closing the menu in the background.
  [ "$r" = "$target" ] && echo "RESULT ok $want changed=1" >&3
  # Repeat Escape until quick settings is dismissed (the TV may ignore keys during signal re-sync).
  n=0; while [ $n -lt 8 ]; do
    keys 41; sleep 0.3; focus | grep -q quicksettings || break; n=$((n+1))
  done
}
attempt() {
  NDEV=$(ls /dev/input | wc -l)
  logcat -T "$(date +"%m-%d %H:%M:%S.000")" -s DispService:I MTSPQ-OEMService:I MTK_PqService:I > "$L" 2>/dev/null &
  LP=$!
  drive | hid - >/dev/null 2>&1
  kill "$LP" 2>/dev/null
  LP=""
  r=$(cat "$R" 2>/dev/null)
}
exec 3>&1
attempt
# Retry once if no DLG change was observed (menu was not ready or TV was busy).
[ -z "$r" ] && { sleep 1; attempt; }
rm -f "$L" "$R"
case "$r" in
  "$target") echo "RESULT ok $want changed=1" ;;
  error*) echo "RESULT $r"; exit 1 ;;
  "") echo "RESULT error option-not-found"; exit 1 ;;
  *) echo "RESULT error state=$r"; exit 1 ;;
esac
