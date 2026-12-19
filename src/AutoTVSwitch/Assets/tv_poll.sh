# AutoTVSwitch: prints "STATE <wakefulness> <hdmi-session-count> [<resumed-activity>]"
# Args: <input-id suffix, e.g. HW2> [full]
inp=${1:-HW2}
w=$(dumpsys power 2>/dev/null | grep -m1 -oE 'mWakefulness=[A-Za-z]+' | cut -d= -f2)
# Empty dumpsys response (system busy) is treated as unknown, never standby.
[ -z "$w" ] && exit 1
c=0
[ "$w" = Awake ] && c=$(dumpsys tv_input 2>/dev/null | grep -cE "inputId: .*/$inp\$")
if [ "$c" != 0 ]; then
  # Resolve all launcher (HOME) activities as pkg/full.Class: once one is in front, HDMI counts as left
  # even if the TV keeps its HDMI session alive for several seconds after pressing Home.
  homes=$(cmd package query-activities --brief -a android.intent.action.MAIN -c android.intent.category.HOME 2>/dev/null | grep / |
    while read -r a; do p=${a%%/*}; k=${a#*/}; case $k in .*) k=$p$k ;; esac; echo "$p/$k"; done)
  f=$(dumpsys window 2>/dev/null | grep -m1 mCurrentFocus)
  for h in $homes; do case "$f" in *"$h"*) c=0; break ;; esac; done
fi
a=""
[ "$2" = full ] && a=$(dumpsys activity activities 2>/dev/null | grep -m1 mResumedActivity | grep -oE 'u0 [^ ]+' | cut -c4-)
echo "STATE $w $c $a"
