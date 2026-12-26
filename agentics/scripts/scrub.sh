#!/bin/sh
# The quick scrub: every check of agentics/rules/scrub.md that is a command, each under its number.
# That file says what each check is for and how what it prints is read; this one only runs them.
#
#   sh agentics/scripts/scrub.sh             every check that is a command, all at once
#   sh agentics/scripts/scrub.sh 2 4 10      those checks alone
#   sh agentics/scripts/scrub.sh --gate      only the checks that print nothing where all is well; fails if one prints
#   sh agentics/scripts/scrub.sh --host      check 12 as well, which asks the host
#   sh agentics/scripts/scrub.sh --unmatched <workflow>   what no entry of its list matches, to be read (check 11)
#
# A check ends as one of four: pass, fail (it printed a finding), candidates (it printed lines to read,
# never a pass), or skipped with the reason. The script exits 1 where a check failed, and 0 otherwise.
#
# What a repository may set, in the scrub: block of its .agentics.yaml, which a sync adds with every value
# empty; an empty value is the default below, and a value in the environment wins over both:
#   plans built notbuilt notdone skip    check 10's words (scrub.md, check 10)
#   kept largest                         check 15's files that are meant, and the most bytes of any other (scrub.md, check 15)
# The places of the machine are read from the repository's root: the folders above it are the machine's
# layout, and check 5 looks for them, so that nothing has to be set anywhere.
# What a toolchain's build reads and writes, and what it publishes, are in agentics/templates/<toolchain>/toolchain.yaml,
# for the toolchains repository.toolchains lists; the host is repository.host.
# And, in the environment only, where a tree is laid out otherwise than the toolkit lays one out:
#   AGENTICS   where the toolkit's folder is; agentics by default
#   theirs     the paths whose text is not the repository's own, for check 9; ^agentics/ by default, and empty
#              where every document is the repository's own
#   templates  files that are templates in all but name, whose placeholders are meant, for check 3; none by default
# The folders of the repository's own rules are read from rules.local in .agentics.yaml, as a sync reads them.
#
# POSIX sh, with git and perl. A check whose tool is not there says so and is skipped; the rest still run.

A=${AGENTICS:-agentics}
theirs=${theirs-^agentics/}
templates=${templates-}

# A value of the scrub: block of .agentics.yaml, its quotes taken off; nothing where it is empty or absent.
scrubvalue() {
  awk -v k="$1" '{ sub(/\r$/, "") }
       /^[A-Za-z]/ { on = ($0 ~ /^scrub:/); next }
       on && $0 ~ "^  " k ":" { v = $0; sub(/^[^:]*:[ \t]*/, "", v)
         if (v ~ /^'\''/) { sub(/^'\''/, "", v); sub(/'\''[ \t]*(#.*)?$/, "", v); gsub(/'\'''\''/, "'\''", v) }
         else if (v ~ /^"/) { sub(/^"/, "", v); sub(/"[ \t]*(#.*)?$/, "", v) }
         else sub(/[ \t]+#.*$/, "", v)
         print v; exit }' .agentics.yaml 2> /dev/null
}
# A value: the environment's, else the settings', else the default.
value() { eval "e=\${$1-}"; [ -n "$e" ] || e=$(scrubvalue "$1"); [ -n "$e" ] || e=$2; printf '%s' "$e"; }

# The places of this machine, as an extended regular expression for check 5, from the repository's root $1:
# the folder under a drive the root is in, in every way a drive is written on Windows, whichever of them the
# root came in (for a root under C:/work: C:\work, C:/work, Git Bash's /c/work, the Linux subsystem's
# /mnt/c/work and Cygwin's /cygdrive/c/work), so that a path written on one side of a machine is found from
# the other; or the two folders above it on a system with one root (/srv/work). Nothing where the root
# sits right under a drive or a home, which the homes of the platforms cover. Set once the root is known.
rootplaces() {
  perl -e '$r = shift; $r =~ s![\\]!/!g; @w = ();
    sub esc { my $s = shift; $s =~ s/([.^\$*+?(){}|\[\]\\])/\\$1/g; return $s }
    $end = "([\\\\/]|[^a-z0-9_-]|\$)";
    if ($r =~ m!^([a-z]):/([^/]+)/!i || $r =~ m!^/(?:mnt/|cygdrive/)?([a-z])/([^/]+)/!i) {
      ($d, $top) = (lc $1, esc($2));
      push @w, "(^|[^a-z0-9])$d:[\\\\/]$top$end", "(^|[^a-z0-9_.~-])/((mnt|cygdrive)/)?$d/$top$end";
    } elsif ($r =~ m!^/([^/]+)/([^/]+)/! && $1 !~ /^(home|users)$/i && $r !~ m!^/(mnt|cygdrive)/[a-z]/!i) {
      push @w, "(^|[^a-z0-9_.~-])/" . esc($1) . "/" . esc($2) . $end;
    }
    print join "|", @w' "$1"
}
places=
# Check 10's words: how one repository's documents say "planned", "done" and "not done".
plans=$(value plans 'ROADMAP.md PLANNED.md docs/planned/*.md')                        # the documents that hold what is planned
built=$(value built '\bBuilt\b(?! (?:when|with|once|only|if|after)\b)')               # how a plan says a thing is done; "Built when" is a condition
notbuilt=$(value notbuilt 'not built yet|come next|are next|is next|not tried')       # how it says a thing is not
notdone=$(value notdone 'does not (translate|support|handle)|not (translated|supported|handled) yet|is not supported')
skip=$(value skip '^agentics/|^docs/planned/|TODO\.md|ROADMAP\.md|PLANNED\.md|IDEAS\.md|VARIANCES\.md')  # where "not done" is the document's own subject

# A check that cannot run prints its reason with this and returns 3.
skipped() { echo "$1"; return 3; }
has() { command -v "$1" > /dev/null 2>&1; }
# The index of each folder of the repository's own rules: rules.local, a list in either form YAML has.
indexes() {
  awk '{ sub(/\r$/, "") }
       /^[A-Za-z]/ { intop = ($0 ~ /^rules:/); insub = 0 }
       intop && /^  local:/ { insub = 1; rest = $0; sub(/^[^:]*:[ \t]*/, "", rest); sub(/[ \t]*#.*$/, "", rest)
         if (rest ~ /^\[/) { gsub(/[][ "]/, "", rest); n = split(rest, a, ","); for (i = 1; i <= n; i++) if (a[i] != "") print a[i] "/AGENTS.md"; insub = 0 }
         next }
       intop && insub && /^    - / { v = $0; sub(/^    - */, "", v); sub(/[ \t]*#.*$/, "", v); gsub(/"/, "", v); if (v != "") print v "/AGENTS.md"; next }
       intop && /^  [A-Za-z]/ { insub = 0 }' .agentics.yaml 2> /dev/null
}
# The toolchains the repository lists, one a line: repository.toolchains, in either form YAML has for a list.
toolchains() {
  awk '{ sub(/\r$/, "") }
       /^  toolchains:/ { on = 1; v = $0; sub(/^[^:]*:[ \t]*/, "", v); sub(/[ \t]*#.*$/, "", v)
         if (v ~ /^\[/) { gsub(/[][ "]/, "", v); n = split(v, a, ","); for (i = 1; i <= n; i++) if (a[i] != "") print a[i]; exit }
         next }
       on && /^    - / { v = $0; sub(/^    - */, "", v); sub(/[ \t]*#.*$/, "", v); gsub(/"/, "", v); if (v != "") print v; next }
       on { exit }' .agentics.yaml 2> /dev/null
}
# Names ended by a zero byte, each once, in the order met: sort -z is not POSIX.
uniqz() { perl -0ne 'print unless $seen{$_}++'; }
# A value of the listed toolchains, from each one's toolchain.yaml, one a line: a string in single quotes as it
# is, a list in brackets an item a line.
fact() {
  toolchains | while read -r tc; do
    [ -f "$A/templates/$tc/toolchain.yaml" ] || continue
    awk -v k="$1" '{ sub(/\r$/, "") }
         $0 ~ "^" k ":" { v = $0; sub(/^[^:]*:[ \t]*/, "", v)
           if (v ~ /^'\''/) { sub(/^'\''/, "", v); sub(/'\''[ \t]*(#.*)?$/, "", v); gsub(/'\'''\''/, "'\''", v); print v }
           else if (v ~ /^\[/) { sub(/^\[/, "", v); sub(/\][ \t]*(#.*)?$/, "", v); n = split(v, a, ","); for (i = 1; i <= n; i++) { gsub(/^[ \t]+|[ \t]+$/, "", a[i]); if (a[i] != "") print a[i] } }
           else { sub(/[ \t]+#.*$/, "", v); print v }
           exit }' "$A/templates/$tc/toolchain.yaml"
  done
}
setting() { awk -v k="$1" '{ sub(/\r$/, "") } $0 ~ "^ *" k ":" { v = $0; sub(/^[^:]*:[ \t]*/, "", v); sub(/[ \t]+#.*$/, "", v); gsub(/"/, "", v); print v; exit }' .agentics.yaml 2> /dev/null; }
# The components that hold derived work, from derived-work in .agentics.yaml: a line each, path|terms|tag|tagged.
declared() {
  awk '{ sub(/\r$/, "") }
       /^derived-work:/ { on = 1; next }
       on && /^[^ #]/ { on = 0 }
       !on || /^ *#/ { next }
       { k = $0; sub(/^[ -]*/, "", k); v = k; sub(/:.*/, "", k)
         sub(/^[^:]*:[ \t]*/, "", v); sub(/[ \t]+#.*$/, "", v); gsub(/["\047]/, "", v) }
       /^ *- / { if (p != "") print p "|" t "|" g "|" s; p = t = g = s = "" }
       k == "path" { p = v } k == "terms" { t = v } k == "tag" { g = v } k == "tagged" { s = v }
       END { if (p != "") print p "|" t "|" g "|" s }' .agentics.yaml 2> /dev/null
}
# The tags of each file named on its input, the names ended by a zero byte: a line a file, its name, a tab, and
# its tags. A tag is found in the first 40 lines, behind any comment mark.
tagsof() { perl -0ne 'chomp; $f = $_; open $h, "<", $f or next; %t = (); { local $/ = "\n"; while (<$h>) { last if $. > 40; s/\r//;
  $t{$2} = 1 if /^([[:alpha:]]{1,3}[[:space:]]+)?[^[:alnum:]"]*SPDX-License-Identifier: *([^ \n]+)/ } } close $h;
  print "$f\t@{[ sort keys %t ]}\n"'; }

# --- 1. Markdown lint ---------------------------------------------------------------------------
# A lint on the PATH is used where there is one; otherwise npx fetches the pinned version.
# The version is pinned, so that a new release of the lint cannot change the verdict: one on the PATH is
# used only where it is this version. Initialization offers to install it.
lintversion=0.23.2
check_1() {
  # What a build wrote is left out, the folders the listed toolchains' toolchain.yaml name: ignored, nobody's to
  # mend. The lint names its version on its first line, so one on the PATH is run, and run again by npx
  # where that line names another.
  out=$(fact output | sort -u)
  set -f; set -- "**/*.md" "#node_modules"
  for d in $out; do set -- "$@" "#**/$d"; done
  set +f
  res=
  if has markdownlint-cli2; then
    res=$(markdownlint-cli2 "$@" 2>&1)
    echo "$res" | head -1 | grep -q "v$lintversion " || res=
  fi
  if [ -z "$res" ]; then
    has npx || { skipped "no markdownlint-cli2 $lintversion and no npx"; return; }
    res=$(npx --yes "markdownlint-cli2@$lintversion" "$@" 2>&1)
  fi
  linted=$(echo "$res" | sed -n 's/^Linting: \([0-9]*\) file.*/\1/p')
  [ -n "$linted" ] && [ "$linted" != 0 ] || { echo "the lint looked at no file:"; echo "$res"; return; }
  echo "$res" | grep -q '^Summary: 0 issues' || echo "$res" | grep -v -e '^markdownlint-cli2 v' -e '^Finding:' -e '^Linting:'
  tracked=$(git ls-files -co --exclude-standard '*.md' | grep -v '^node_modules/' \
    | O="$out" perl -ne 'BEGIN { @o = split " ", $ENV{O} } $f = $_; print unless grep { $f =~ m!(^|/)\Q$_\E/! } @o' | grep -c .)
  [ "$linted" -le "$tracked" ] || echo "the lint read $linted files, and git has $tracked: a folder of output is still read"
}

# --- 2. Relative links resolve ------------------------------------------------------------------
# One program: a loop of the shell starts several for every link. Fenced and indented code and inline
# code are blanked, since a document that describes this check holds link-shaped text that is not a link.
# The index of each folder of the repository's own rules links from the root, where the sync copies its rows.
check_2() {
  git ls-files -co --exclude-standard '*.md' | grep -v 'agentics/templates/' | I=" $(indexes | tr '\n' ' ') " perl -ne 'chomp; $f = $_; $index = index($ENV{I}, " $f ") >= 0;
    open $h, "<", $f or next; { local $/; $t = <$h> } ($d = $f) =~ s![^/]*$!!; $d = "" if $index;
    $t =~ s/\r//g; $t =~ s/^ *```.*?^ *```[^\n]*//msg; $t =~ s/^    [^\n]*//mg; $t =~ s/`[^`\n]*`//g;
    for ($t =~ /\]\(([^)#\s][^)\s]*)(?:\s+"[^"\n]*")?\)|^\[[^\]\n^][^\]\n]*\]: +([^ #\n][^ \n]*)/mg) { next unless defined; next if /^(https?:|mailto:)/;
      ($p = $_) =~ s/#.*//;
      # A link that leaves the repository, by climbing above its root or by an absolute path, leads to what
      # only this machine has: a finding whether or not the file is there.
      @s = (); $out = $p =~ m!^(/|[A-Za-z]:)!;
      for my $c (split m!/!, "$d$p") { next if $c eq "" || $c eq "."; if ($c eq "..") { if (@s) { pop @s } else { $out = 1; last } } else { push @s, $c } }
      if ($out) { print "$f -> $_: leaves the repository\n"; next }
      print "$f -> $_\n" unless -e "$d$p" }'
}

# --- 3. No unfilled placeholders ----------------------------------------------------------------
# A workflow is left out: the host's own expressions are written between the same braces.
check_3() {
  git ls-files '*.md' '*.yaml' | grep -v 'agentics/templates/' \
    | { if [ -n "$templates" ]; then grep -v -E "$templates"; else cat; fi; } \
    | perl -ne 'chomp; $f = $_; open $h, "<", $f or next; $in = 0;
      while (<$h>) { if (/^ *```/) { $in = !$in; next } next if $in || /^    /; s/`[^`]*`//g; print "$f:$.:$_" if /\{\{/ } close $h'
}

# --- 4. No mixed line endings within a file -----------------------------------------------------
# Each file read once; one with a zero byte is binary, as git tells one, and has no endings to mix.
check_4() {
  git ls-files -z | perl -0ne 'chomp; $f = $_; open $h, "<:raw", $f or next; { local $/; $t = <$h> }
    next if $t =~ /\0/; $cr = () = $t =~ /\r/g; $lf = () = $t =~ /\n/g;
    print "mixed: $f ($cr CR, $lf LF)\n" unless $cr == $lf || $cr == 0'
}

# --- 5. Privacy: paths and addresses ------------------------------------------------------------
# What git tracks, and a new file not yet added; nothing ignored, no binary. A path in the home of a user on
# any platform, an address of a mail host most people have, and the places of this machine, the folders
# above the repository's root. The backslash is matched by
# a bracket expression, [\]: an escaped one inside an alternation breaks the groups apart. Derived files
# are passed over, the kinds a component's declaration names: their text is another party's, an example
# path in its comments among it, and check 14 holds them to their terms.
check_5() {
  pattern='[a-z]:[\]users[\]|/(home|users)/[a-z]|@(gmail|outlook|hotmail)\.'
  [ -z "$places" ] || pattern="$pattern|$places"
  set -f
  # Everything but the kinds of file each component's declaration names.
  theirs_paths=$(declared | while IFS='|' read -r path terms tag tagged; do
    for kind in $tagged; do echo ":(exclude,glob)$path/**/$kind"; done
  done)
  git grep -nIiE --untracked "$pattern" -- . $theirs_paths
  # Of those kinds, a file whose tag is not the component's is the repository's own, and is swept: a
  # program of its own beside the derived files, or one with no tag yet.
  tab=$(printf '\t')
  own="$scrubdir/5.own"
  declared | while IFS='|' read -r path terms tag tagged; do
    for kind in $tagged; do git ls-files -co --exclude-standard -z -- ":(glob)$path/**/$kind"; done \
      | uniqz | tagsof | while IFS="$tab" read -r f found; do
          case " $found " in *" $tag "*) ;; *) printf '%s\0' "$f" ;; esac
        done
  done > "$own"
  # An empty list would have git grep search everything: it is run only on a list that has a name.
  [ ! -s "$own" ] || xargs -0 git grep -nIiE --untracked "$pattern" -- < "$own"
  set +f
  return 0
}

# --- 5. Privacy: a path on a drive -------------------------------------------------------------
# Every path that names a drive letter, to be read, but those every machine has: one of a machine's own
# layout is made relative or a neutral example.
# Derived files are passed over, as in the sweep above.
check_5d() {
  set -f
  theirs_paths=$(declared | while IFS='|' read -r path terms tag tagged; do
    for kind in $tagged; do echo ":(exclude,glob)$path/**/$kind"; done
  done)
  # A path every machine has is passed over: the system's folders and a tool's install location, and a path
  # written with a placeholder, <you> say.
  git grep -nIE --untracked '(^|[^A-Za-z0-9])[A-Za-z]:[\/][^/]' -- . ":!$A" $theirs_paths \
    | grep -v -i -E '[a-z]:[\/]{1,2}(windows|program files|program files \(x86\)|programdata)[\/]|[a-z]:[\/][^ ]*<[a-z]' || true
  set +f
  return 0
}

# --- 5. Privacy: communications with another party ----------------------------------------------
check_5c() {
  [ "$(setting publish-safe)" != false ] || { skipped "publish-safe is false"; return; }
  said='(settled|confirmed|agreed|cleared|approved|arranged|discussed) (with|by) |they (agreed|confirmed|approved|allowed|answered|replied|said|told)|(told|wrote|emailed|asked) (us|them)|their (answer|reply|approval|permission|consent|email|letter)|permission (from|of) |(gave|granted) (us )?permission|their go-ahead|go-ahead (from|of|by) |(gave|got|had|given) (us )?(the|a|their) go-ahead'
  git grep -niE "$said" -- . ":!$A"
  git log --all -i -E --grep="$said" --format='commit %h %s'
  return 0
}

# --- 7. No row twice in AGENTS.md ---------------------------------------------------------------
# The row that heads a table, with dashes under it, is passed over: two tables of one shape share it.
check_7() {
  [ -f AGENTS.md ] || { skipped "no AGENTS.md"; return; }
  perl -e '@l = <>; s/\r?\n// for @l; for $i (0 .. $#l) { $_ = $l[$i]; next unless /^\| /;
    next if ($l[$i + 1] // "") =~ /^\|[-: |]+$/; print "$_\n" if $n{$_}++ == 1 }' AGENTS.md
}

# --- 8. Baseline drift (.NET) -------------------------------------------------------------------
# The newline-normalized bytes are hashed: dotnet new writes CRLF, and a checkout elsewhere has LF.
check_8() {
  toolchains | grep -qx dotnet || { skipped "dotnet is not listed"; return; }
  has dotnet || { skipped "no dotnet on this machine"; return; }
  if has sha256sum; then sum=sha256sum; elif has shasum; then sum="shasum -a 256"; else skipped "no sha256sum or shasum"; return; fi
  scratch="$(git rev-parse --git-dir)/scrub-baseline.$$"
  for f in .editorconfig .gitignore .gitattributes; do
    marker=$(sed -n '/agentics-baseline:/{p;q;}' "$f" 2> /dev/null)
    [ -n "$marker" ] || continue
    name=$(echo "$marker" | sed -n 's/.*source=\([^ ]*\).*/\1/p')
    want=$(echo "$marker" | sed -n 's/.*sha256=\([0-9a-f]*\).*/\1/p')
    sdk=$(echo "$marker" | sed -n 's/.*sdk=\([^ ]*\).*/\1/p')
    dotnet new "$name" -o "$scratch/$name" > /dev/null 2>&1 || { echo "$f: dotnet new $name failed"; continue; }
    got=$(tr -d '\r' < "$scratch/$name/$f" | $sum | cut -d' ' -f1)
    [ "$got" = "$want" ] || echo "$f: drifted from the template of SDK $sdk; this machine has $(dotnet --version)"
  done
  rm -rf "$scratch"
}

# --- 9. No rule stated twice: a sentence in two documents ---------------------------------------
# Code, tables, headings and the address lines of links are not compared, nor a sentence that is a
# citation and little else. A sentence is the same in a paragraph or heading an item of a list.
check_9() {
  git ls-files '*.md' | grep -v '^agentics/templates/' | grep -v "^$A/templates/" | T="$theirs" perl -ne 'chomp; $f = $_; open $h, "<", $f or next; { local $/; $t = <$h> }
    $t =~ s/\r//g; $t =~ s/^ *```.*?^ *```[^\n]*|^\|[^\n]*|^#[^\n]*|^\[[^\]\n]+\]: [^\n]*//msg;
    $t =~ s/\n\n {4,}(?![-*+] |\d+\. )[^\n]*(?:\n {4,}[^\n]*)*//g;
    for (split /(?<=[.:;?!])\s+|\n\s*\n|\n\s*(?=[-*+] |\d+\. )/, $t) { s/\s+/ /g; s/^ ?(?:[-*+]|\d+\.) //; s/^ | $//g;
      ($r = $_) =~ s/\[[^\]]*\](?:\([^)]*\)|\[[^\]]*\])|`[^`]*`|(?<!\*)\*[^*]+\*(?!\*)//g; next if (() = $r =~ /\w+/g) < 6;
      $k = lc; $k =~ s/[^a-z0-9 ]//g; $k =~ s/ +/ /g; $k =~ s/^ | $//g;
      if (($k =~ tr/ //) >= 11) { $w{$k}{$f} = 1; $s{$k} //= $_ } }
    END { for (sort keys %w) { @f = sort keys %{ $w{$_} }; next unless @f > 1 && ($ENV{T} eq "" || grep { !/$ENV{T}/ } @f);
      print scalar(@f), " documents: $s{$_}\n", map { "  $_\n" } @f } }'
}

# --- 10. TODO.md is still true: the plans' signals ----------------------------------------------
check_10() {
  here=; for f in $plans; do [ -f "$f" ] && here="$here $f"; done
  [ -n "$here" ] || echo "plans: none of these is here: $plans"
  [ -z "$here" ] || cat $here | B="$built" perl -0777 -ne 'print "the word for done, $ENV{B}, stands nowhere in the plans\n" unless /$ENV{B}/'
  # A section of a plan that says both that it is not built and that it is.
  for f in $here; do B="$built" N="$notbuilt" perl -e '$f = shift; open $h, "<", $f or exit; { local $/; $t = <$h> } $t =~ s/\r//g; $n = 1;
    for (split /^(?=## )/m, $t) { ($s) = /^## (.*)/; @no = /($ENV{N})/ig; $yes = () = /$ENV{B}/g;
      print "$f:$n: $s: says @no, and built $yes times\n" if @no && $yes; $n += tr/\n// }' "$f"; done
  # A list of three steps or more, each of which says it is built.
  for f in $here; do B="$built" perl -e '$f = shift; open $h, "<", $f or exit; { local $/; $t = <$h> } $t =~ s/\r//g;
    for (split /^(?=#)/m, $t) { @steps = split /^(?=\d+\. )/m; shift @steps;
      print "$f: ", (/^#+ (.*)/)[0], ": ", scalar(@steps), " steps, each built\n" if @steps >= 3 && !grep { !/$ENV{B}/ } @steps }' "$f"; done
  # Outside the plans, a sentence that says something is not done.
  # /dev/null beside the files, so that grep names the file even in a batch of one.
  git ls-files '*.md' | grep -v -E "$skip" | tr '\n' '\0' | xargs -0 grep -n -i -E "$notdone" /dev/null
  return 0
}

# --- 11. A pipeline's trigger list is still true ------------------------------------------------
# The first list of paths in a workflow, one a line.
triggers() {
  awk '{ sub(/\r$/, "") }
       /^ *paths:/ { if (seen) exit; seen = 1; next }
       seen && /^ *(#|$)/ { next }
       seen && /^ *- / { sub(/^ *- */, ""); gsub(/["\047]/, ""); print; next }
       seen { exit }' "$1"
}
# What a build reads is each listed toolchain's reads; the pipelines are the host's, GitHub's only yet.
check_11() {
  h=$(setting host); [ -n "$h" ] || h=github
  [ "$h" = github ] || { skipped "no check of pipelines on $h yet"; return; }
  [ -n "$(git ls-files '.github/workflows/*.yml')" ] || { skipped "no pipeline is tracked"; return; }
  reads=$(fact reads | paste -s -d '|' -)
  [ -n "$reads" ] || reads='^$'
  for w in $(git ls-files '.github/workflows/*.yml'); do
    # One no change starts has no list to be true: it is called by another, started by hand or by the clock.
    # It is passed over for a trigger of that kind it names, not for a push it does not: `on: [push]` names
    # no `push:` key and is still started by every change.
    if grep -q -E "^  (workflow_call|workflow_dispatch|schedule):|^[\"']?on[\"']?:.*(workflow_call|workflow_dispatch|schedule)" "$w" \
      && ! grep -q -E "^  (push|pull_request|pull_request_target):|^[\"']?on[\"']?:.*(push|pull_request)" "$w"; then continue; fi
    [ -n "$(triggers "$w")" ] || { echo "$w: no list, so every change starts it"; continue; }
    triggers "$w" | grep -v '^!' | while read -r p; do
      [ -n "$(git ls-files -- ":(glob)$p")" ] || echo "$w: matches nothing: $p"
    done
    grep -q '^  pull_request:' "$w" || continue
    git ls-files -- $(triggers "$w" | grep -v '^!' | sed 's/^/:(glob)/') | grep -q -E "$reads" || continue
    git ls-files -- . $(triggers "$w" | grep -v '^!' | sed 's/^/:(exclude,glob)/') \
      | grep -v "^$A/" \
      | grep -E "$reads" \
      | sed "s|^|$w: read by a build, and no entry matches it: |"
  done
  # What the change request's list has and the publishing one lacks.
  d=.github/workflows/dev.yml; c=.github/workflows/ci.yml
  if [ -f "$d" ] && [ -f "$c" ]; then
    triggers "$d" | grep -v -e '^!' -e '^\.github/workflows/' | while read -r p; do
      triggers "$c" | grep -qxF -- "$p" || echo "$c: on $d's list and not on this one: $p"
    done
  fi
}

# --- 12. The host's packages are as private as they are meant to be -----------------------------
check_12() {
  [ $host = 1 ] || { skipped "it asks the host: --host runs it"; return; }
  h=$(setting host); [ -n "$h" ] || h=github
  [ "$h" = github ] || { skipped "no check of packages on $h yet"; return; }
  [ "$(setting pipeline)" != none ] || { skipped "delivery.pipeline is none"; return; }
  types=$(fact packages | sort -u)
  [ -n "$types" ] || { skipped "no listed toolchain publishes packages to the host"; return; }
  has gh || { skipped "no gh on this machine"; return; }
  repo=$(gh repo view --json nameWithOwner --jq .nameWithOwner 2> /dev/null) || { skipped "no remote the host knows"; return; }
  owner=${repo%%/*}
  case "$(gh api "users/$owner" --jq .type)" in Organization) scope="orgs/$owner" ;; *) scope="users/$owner" ;; esac
  for type in $types; do
    list=$(gh api --paginate "$scope/packages?package_type=$type" \
      --jq ".[] | select(.repository.full_name == \"$repo\") | \"$type \(.name) \(.visibility)\"" 2>&1) \
      || { skipped "the stored login cannot read packages"; return; }
    echo "$list" | grep -v ' private$' | grep .
  done
  return 0
}

# --- 13. A toolchain's root files are where the list says ---------------------------------------
check_13() {
  for m in "$A"/templates/*/manifest; do [ -f "$m" ] && break; done
  [ -f "$m" ] || { skipped "no toolchain's folder under $A/templates"; return; }
  listed_toolchains=$(toolchains)
  for m in "$A"/templates/*/manifest; do
    [ -f "$m" ] || continue
    tc=$(basename "$(dirname "$m")"); root="$A/templates/$tc/root"
    [ -d "$root" ] || continue
    listed=$(echo "$listed_toolchains" | grep -cx "$tc")
    (cd "$root" && find . -type f) | sed 's|^\./||' | while read -r f; do
      if [ "$listed" = 0 ] && [ -e "$f" ]; then echo "$f: a root file of $tc, which is not listed"; fi
      if [ "$listed" != 0 ] && [ ! -e "$f" ]; then echo "$f: missing, and $tc is listed"; fi
    done
  done
}

# --- 14. Derived work is marked -----------------------------------------------------------------
# Every file git does not ignore, tracked or not, the first 40 lines of each, in one program. The tag is
# found behind any comment mark, and outside a component only in the kinds of file the declaration names.
check_14() {
  [ -n "$(declared)" ] || { skipped "no component holds derived work"; return; }
  tab=$(printf '\t')
  own=$(setting licence)
  set -f
  declared | while IFS='|' read -r path terms tag tagged; do
    if [ ! -f "$terms" ]; then echo "$path: no terms file at $terms"
    elif ! grep -q -F -- "$tag" "$terms"; then echo "$terms: does not name the tag $tag"; fi
    for pattern in $tagged; do
      git ls-files -co --exclude-standard -z -- ":(glob)$path/**/$pattern"
    done | uniqz | tagsof | while IFS="$tab" read -r f found; do
      case "$found" in
        '') echo "$f: no tag" ;;
        "$own" | "$tag") ;;
        *) echo "$f: tagged $found, and not $own or $tag" ;;
      esac
    done
    # .NET: a package of the component names the terms file as its licence.
    projects=$(git ls-files -co --exclude-standard -- ":(glob)$path/**/*.csproj")
    if [ -n "$projects" ] && ! echo "$projects" | tr '\n' '\0' | xargs -0 grep -l -F PackageLicenseFile > /dev/null; then
      echo "$path: no project names a licence file"
    fi
    # Outside the component: the same kinds of file, read the same way.
    kinds=
    for pattern in $tagged; do kinds="$kinds :(glob)**/$pattern"; done
    git grep --untracked -l -z -F -e "SPDX-License-Identifier: $tag" -- $kinds ":(exclude)$path" \
      | tagsof | while IFS="$tab" read -r f found; do
          case " $found " in *" $tag "*) echo "$f: tagged $tag, outside $path" ;; esac
        done
  done
  set +f
}

# --- 15. Nothing built and nothing huge is tracked ----------------------------------------------
# Each tracked file's size as git keeps it, from the index, so that line endings in the working tree change
# nothing, as in the commit hook; and its first 8000 bytes read: one with a zero byte among them is binary,
# as git tells one. A picture is binary by nature and asked only its size; what the repository names as
# meant is asked neither. A submodule's entry is no file. A name with a line break in it cannot go down a
# pipe of lines, and is a finding of its own, on the error stream, which the run reads with the rest.
check_15() {
  git ls-files -s -z | perl -0ne 'chomp; next unless /^(?!160000)\d+ ([0-9a-f]+) 0\t(.*)$/s; ($h, $f) = ($1, $2);
      if ($f =~ /\n/) { $f =~ s/\n/ /g; print STDERR "unreadable name: $f\n" } else { print "$h $f\n" }' |
    git cat-file --batch-check='%(objectsize) %(rest)' |
    kept=$(value kept '') largest=$(value largest 1048576) perl -ne 'chomp; ($s, $f) = split / /, $_, 2;
      next if length $ENV{kept} && $f =~ /$ENV{kept}/;
      if ($f !~ /\.(png|jpe?g|gif|ico|webp)$/ && open my $h, "<:raw", $f) {
        read $h, my $b, 8000; if ($b =~ /\0/) { print "binary: $f\n"; next } }
      print "large: $f ($s bytes)\n" if $s > $ENV{largest}'
}

# --- the run ------------------------------------------------------------------------------------

title() {
  case "$1" in
    1) echo "Markdown lint" ;; 2) echo "Relative links resolve" ;; 3) echo "No unfilled placeholders" ;;
    4) echo "No mixed line endings" ;; 5) echo "Privacy: paths and addresses" ;; 5d) echo "Privacy: a path on a drive" ;;
    5c) echo "Privacy: communications" ;;
    7) echo "AGENTS.md: no row twice" ;; 8) echo "Baseline drift" ;; 9) echo "No rule stated twice: signals" ;;
    10) echo "TODO.md is still true: signals" ;; 11) echo "A pipeline's trigger list" ;; 12) echo "The host's packages" ;;
    13) echo "A toolchain's root files" ;; 14) echo "Derived work is marked" ;;
    15) echo "Nothing built or huge is tracked" ;;
  esac
}
# What a check prints is a finding, or lines to read.
candidates() { case " 5c 5d 9 10 11 " in *" $1 "*) return 0 ;; esac; return 1; }

# What no entry of a workflow's list matches, to be read: check 11's last step.
if [ "${1-}" = --unmatched ]; then
  # From the root, as the rest; a workflow named from a subfolder is named from the root first.
  case "${2-}" in /*) w=$2 ;; *) w="$(git rev-parse --show-prefix 2> /dev/null)${2-}" ;; esac
  cd "$(git rev-parse --show-toplevel)" || exit 2
  [ -f "$w" ] || { echo "scrub.sh: --unmatched takes a workflow file" >&2; exit 2; }
  git ls-files -- . $(triggers "$w" | grep -v '^!' | sed 's/^/:(exclude,glob)/')
  exit 0
fi

gate=0; host=0; which=
for a in "$@"; do
  case "$a" in
    --gate) gate=1 ;;
    --host) host=1 ;;
    -h | --help) awk 'NR == 1 { next } /^#/ { sub(/^# ?/, ""); print; next } { exit }' "$0"; exit 0 ;;
    5) which="$which 5 5d 5c" ;;
    12) which="$which 12"; host=1 ;;
    1 | 2 | 3 | 4 | 7 | 8 | 9 | 10 | 11 | 13 | 14 | 15) which="$which $a" ;;
    *) echo "scrub.sh: no check $a; checks 6 and the index of 7 are read, not run" >&2; exit 2 ;;
  esac
done
named=0; [ -z "$which" ] || named=1
[ -n "$which" ] || if [ $gate = 1 ]; then which="1 2 3 4 5 7 13 14 15"; else which="1 2 3 4 5 5d 5c 7 8 9 10 11 12 13 14 15"; fi
[ $host = 1 ] && case " $which " in *" 12 "*) ;; *) which="$which 12" ;; esac

root=$(git rev-parse --show-toplevel 2> /dev/null) || { echo "scrub.sh: not inside a git repository" >&2; exit 2; }
cd "$root" || exit 2
# The settings are at the root of every repository the toolkit sets up; without them nothing here is known.
[ -f .agentics.yaml ] || { echo "scrub.sh: no .agentics.yaml at $root: not a repository the toolkit set up" >&2; exit 2; }
has perl || { echo "scrub.sh: needs perl" >&2; exit 2; }
places=$(rootplaces "$root")
now() { perl -MTime::HiRes=time -e 'printf "%.1f", time'; }
scrubdir="$(git rev-parse --git-dir)/scrub.$$"
# An interrupt ends the run, and the folder goes with the exit.
mkdir -p "$scrubdir" && trap 'rm -rf "$scrubdir"' EXIT && trap 'exit 130' INT TERM

t0=$(now)
for n in $which; do
  ( s=$(now); check_$n > "$scrubdir/$n" 2>&1; echo $? > "$scrubdir/$n.rc"; e=$(now); echo "$s $e" > "$scrubdir/$n.t" ) &
done
wait

failed=0; np=0; nf=0; nc=0; ns=0
for n in $which; do
  rc=$(cat "$scrubdir/$n.rc"); lines=$(grep -c . "$scrubdir/$n")
  secs=$(awk '{ printf "%.1f", $2 - $1 }' "$scrubdir/$n.t")
  if [ "$rc" = 3 ]; then result="skipped: $(head -1 "$scrubdir/$n")"; ns=$((ns + 1)); show=0
  elif [ "$lines" = 0 ]; then result=pass; np=$((np + 1)); show=0
  elif [ "$n" = 9 ]; then result="$(grep -c "^[0-9]* documents:" "$scrubdir/$n") sentences, not judged"; nc=$((nc + 1)); show=1
  elif candidates "$n"; then result="$lines lines, not judged"; nc=$((nc + 1)); show=1
  else result="fail, $lines lines"; nf=$((nf + 1)); failed=1; show=1; fi
  printf '%-4s %-34s %6ss  %s\n' "$n" "$(title "$n")" "$secs" "$result"
  [ $show = 0 ] || sed 's/^/       /' "$scrubdir/$n"
done
# What no command here does, so that a clean run is not read as the whole of the quick scrub.
[ $gate = 1 ] || [ $named = 1 ] || echo "not run here: check 6 and the index of check 7, which are read; check 9's headings and names of the code, which have no command yet"
printf 'quick scrub%s: %s pass, %s fail, %s with candidates, %s skipped, in %ss\n' \
  "$( [ $gate = 1 ] && echo ' (gate)')" "$np" "$nf" "$nc" "$ns" "$(awk -v a="$t0" -v b="$(now)" 'BEGIN { printf "%.1f", b - a }')"
exit $failed
