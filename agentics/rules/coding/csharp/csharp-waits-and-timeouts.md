# C# waits, delays and timeouts

Applies when writing a wait, a delay, a retry, a poll, a timeout, a
background loop, or the reader of a stream or a subscription, and when
writing a test of any of them.
The general rules in [csharp-coding-rules.md](csharp-coding-rules.md) still apply.

- **A timeout needs a reason of its own.** Two good ones: the wait holds
  something that should not be held for long, a database command, a lock, a
  connection, or waits on someone outside the process who may never answer;
  or the caller has something better to do than wait, such as reporting
  progress and waiting again. "So that a hang shows up" is not one.
  A hang is a fault with a cause, and a limit added to expose it hides the
  cause behind a number and fails on a slow day. Find what never arrived.
- **A call that can block on something outside the process takes the
  overload with a timeout, where there is one.** That is the first reason
  above: an awaited call to a database, a network service or another process
  holds a connection while it waits, and the other side may never answer.
  Most such calls offer it, a command timeout, a deadline, a `timeout`
  argument; prefer that to a wait built around the call, because the callee
  can then stop its own work and release what it holds. Where the duration
  is long, it is a named value a test can shorten, as below.
- **A stream has no single call to put a timeout on.** An `IAsyncEnumerable`,
  a subscription, a channel reader waits between items for as long as there
  is nothing to send, which is what it is for; a quiet stream is not a slow
  one. Do not wrap each `MoveNextAsync` in a timeout to find out whether the
  other end is alive. If the code must know that, and only then, the source
  sends a heartbeat on an interval and the reader gives up when several are
  missed: the wait is then for something that is promised to arrive. A
  heartbeat is machinery on both ends and a reason to disconnect a healthy
  peer on a bad day, so it is for the critical case where silence cannot be
  told from failure any other way, with the reason written beside it.
- **A background loop never ends in silence.** A loop that follows, polls or
  renews for others, and that ends for any reason but being stopped, records
  why, logs it, and fails everyone waiting on what it produces, at once and
  from then on. The quiet alternative is a caller that waits for good on
  something that will never come, with nothing in any log.

      try
      {
          while (!stopping.IsCancellationRequested) { await FollowOnceAsync(stopping); }
      }
      catch (Exception) when (stopping.IsCancellationRequested) { }   // stopped
      catch (Exception exception) { Fail(exception); }                // not stopped: say so

  Catch a cancellation as "stopping" only when the loop's own token asked for
  it. One that came from anywhere else is a failure like any other.
- **Know what a dependency's wait does when nothing happens.** A library
  call that waits for an event often gives up after a time of its own and
  throws. On a quiet system that is the normal case, once per interval, and
  a loop that takes it for its end stops for good the first time nothing
  happens for that long. Read what the call throws when idle before writing
  the loop around it, and test the idle case.
- **Ask, then look; never look, then ask.** A reader that finds nothing and
  then asks "is there more to come?" can be told "no" about something that
  arrived between its look and its question, and wait behind it for good.
  Take the answer first: if it was "nothing more" before the look began, the
  look saw everything.
- **No long duration is a literal at its call site.** A lease, an interval, a
  wait given to a library: each is a named value in one place, with what it
  is for.
- **Where the code owns the wait, time goes through `TimeProvider`**:
  `Task.Delay(interval, timeProvider, token)`, `WaitAsync(timeout,
  timeProvider, token)`. A test then moves the clock and waits for nothing.
- **Where a library owns the wait, the duration is passed in** and kept as a
  value a test can shorten. `internal`, reached through `InternalsVisibleTo`,
  when no host has a reason to change it: not every duration is a setting,
  and a public option is a promise.
- **Durations that depend on each other are derived, not set side by side.**
  A lease renewed at a third of its length is `lease / 3`, not a second
  constant: shortened for a test, the lease keeps the room it had for two
  failed renewals. Two constants that only happen to be in ratio stop being
  so the first time one of them is changed.
