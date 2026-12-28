# Another's work, kept as it was published

Applies when a repository holds, or is, a copy of another author's
programs or tests, kept as they were published so that a check has a
fixed set to fetch and run; and when a run of such work needs it changed.
It is the third of the rules on what is not the repository's own to
license. A package that is only referred to is
[`dependencies.md`](dependencies.md). What is made from another's work, a
translation or a port, is [`derived-work.md`](derived-work.md). Whether a
suite may be fetched, committed or published at all is
[`delivery/checks-on-demand.md`](delivery/checks-on-demand.md), *A suite
that is another's*, which is read first: everything here begins from the
owner's word there.

A copy kept so is called a saved copy.

## What may be a saved copy

**Only what its owner has said may be committed**, by the record that
*A suite that is another's* asks for. An agent that finds no record does
not make a copy.

- **Files whose own text says permissive terms**, and the same of every
  file each program is built with. A statement at the root of a
  collection is not enough: a collection often holds files under other
  terms than its root says, and a file that says nothing is left out.
- **Or a work its publisher released as a whole under a statement of its
  own**, published with the work, that puts it in the public domain or
  allows it to be passed on freely, where the files carry no terms in
  their text. The statement is kept in the copy word for word, with
  where it was published, and what it asks of whoever passes the work on
  is done there: an acknowledgment, a note that nothing was altered.
- **Left out**: a version of another author's work that a file carries
  along, even under permissive terms. That work has its own source.

## How it is kept

- **Every file is as it was published, byte for byte.** Nothing is
  converted on the way in or out: line endings are left alone, `* -text`
  for git.
- **It says where it is from**: the address, and the commit it was taken
  at; or the archive and its hash, where there is no commit.
- **A list of its files, with each one's size and hash**, so that any
  file can be checked by whoever has it.
- **A list of what was left out, and why**, where it is a part of a
  larger work: a reader sees what was judged and how.
- **The script that made it is in it**, and makes it again or sets the
  copy against its source, file by file. A copy that cannot be shown to
  be what was published is only somebody's files.
- **A tag marks the copy as it was first made**, before any correction.

## Whose terms it carries

- **Its files' own, never the repository's usual ones.** Its licence file
  has the terms the files state, or the publisher's statement.
- **What was added is few and named**: a README, the licence file, the
  lists, the script. They are under the same terms as the files, or
  given up to the public domain where the work is in it, so that the
  whole is under one.
- **Its first lines say that it is unofficial**, and that its author
  neither made the copy nor has any part in it. Nothing in it reads as
  the author's approval.
- **It is a faithful copy with no warranty**, and says so: those who
  keep it wrote none of it and answer for none of it. It says where a
  holder of rights may ask for something to be taken out.

## A correction, and a change that is none

**A correction is of a fault**, a program that does not build, a
statement that is wrong, and it is taken only where it was published
under terms that allow it. Each is a commit of its own, after the tag,
that names where it comes from.

**A change that is no correction is never made in the copy.** A run
often needs one: a seed for random numbers, so that two runs print the
same; a line that no compiler takes. Whoever runs the copy keeps such a
change as a patch of their own.

- **A patch is a unified diff against the copy's layout**, with its
  reason in its first lines, kept in the repository that runs the copy
  and never in the copy.
- **It is applied to a copy of a program before that is built**, and the
  saved copy is never changed by a run. A run says which patches it
  applied, and a patch that no longer fits is a result of its own, not
  a failure of the program.
- **A patch is under the terms of the file it changes**, since it shows
  lines of that file and a file with a patch applied is to be under one
  licence. The folder of patches has those terms' text, and the
  repository's notice says that its own licence does not cover that
  folder. A patch that only takes lines away holds nothing of the
  repository's.
- **Where the publisher's statement asks that an alteration be said**, a
  patch says in its first lines that a copy with it applied is an
  altered one.
- **The saved copy's README says where the patches are** of the project
  it was made for, and that nothing in the copy is patched: whoever
  fetches the copy alone may want them.
- **Patches of one kind are written by a script** from a rule, a seed
  put before a program's first statement say, and one made by hand
  stands beside them.

**A test that is faulty** in a way that is not the repository's to mend
is one of two:

| The test | What is done |
|---|---|
| tells something, and its terms allow the change | mended by a patch, with the fault in the patch's first lines |
| tells little, or its terms do not allow it, or the fault is not plain | left out of the run by name, with why |

## Where it lives

- **In a repository of its own**, where others may want it without the
  rest, or where it is large. It is named for the work it holds and
  carries no prefix that says whose a repository is, since it is not the
  owner's work.
- **Such a repository has no pipeline**, and its host's pipelines are
  switched off: it holds no code of the owner's to build. Its files are
  changed by its script and by nothing else, so it is not initialized
  with the toolkit.
- **Or in a folder of the repository that runs it**, where it is small
  and nobody wants it alone. Everything above holds, and the folder
  gives what a repository of its own would:
  - **The folder is the copy's and nothing else's.** `.gitattributes`
    has `<folder>/** -text`, and no other rule reaches into it.
  - **Its README and its licence file are in the folder**, and the
    repository's notice says that the repository's licence does not
    cover the folder, and whose work it is.
  - **There is no tag.** The folder's README names the commit that
    added the copy, and a correction is a commit that changes nothing
    outside the folder.
  - **The script that sets it against its source** is the repository's,
    kept with the tool that runs the copy, and a pipeline may run it.
  - **It moves to a repository of its own** when somebody wants it
    alone, with its history begun again from what was published.
- **A repository of its own is private until it has been looked over**,
  and is made public by its owner. Another repository's pipeline can
  fetch it only then, and some of a host's protections can be set only
  then:
  the host file of [`source-control/source-control.md`](source-control/source-control.md).
- **A pipeline fetches it at a commit or a tag its file names**, as any
  suite: [`delivery/checks-on-demand.md`](delivery/checks-on-demand.md),
  *What one is asked when it is started*.

## Review

- Is there a record of the owner's word for this work?
- Does every file say its terms, or is the publisher's statement in the
  copy word for word?
- Does the script show the copy to be its source, file by file?
- Do the first lines say unofficial, and name no approval?
- Is every change after the tag a correction with its source named?
- Is a change that is no correction a patch elsewhere, under the terms
  of the file it changes, with its reason in its first lines?
