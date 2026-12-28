# Critter Stack repros

**TL;DR:** 39 small programs, each of which shows one fault or gap in Wolverine, Marten, JasperFx, Bobcat or CritterWatch. They turned up while building [CritterCabs](https://github.com/erikshafer/CritterCabs), a reference project for the Critter Stack.

- **A program ends with 1 while its fault is there, and with 0 once it is fixed.** So it can be run again on each new release.
- **Each has a comparison beside the fault**: the same thing without its cause, which works today. If a comparison fails, the program ends with 2: then the repro is broken, and says nothing about the fault.
- **Last run on 2026-12-27**: on the newest releases, 37 show their fault and the two for JasperFx are fixed. On Wolverine's main branch, at [`30b5b4b`](https://github.com/JasperFx/wolverine/commit/30b5b4b), 17 of its 28 are fixed as well. Those have a ✅ below, and should be fixed in the release after 7.4.3. `frozen-leader` was added on 2026-12-28 and shows its fault on a later main, [`b500acc`](https://github.com/JasperFx/wolverine/commit/b500acc). The one for Marten shows its fault on Marten's master too, at [`7276813`](https://github.com/JasperFx/marten/commit/7276813).

Some of these have no issue yet. When one gets an issue, its row links it.

## What you need

- The .NET 11 SDK (`global.json` asks for 11.0.100 or a later 11.0 feature band).
- Docker, running, for those marked with a database (🐘). Each starts and removes its own PostgreSQL 19 with Testcontainers.
- Chrome, for `critterwatch/killed-node` alone.
- Linux or macOS, for `wolverine/frozen-leader` alone. It freezes a process with `kill -STOP`.

## Running it

One of them, which is one C# file:

```sh
dotnet run --file wolverine/two-reminders.cs
```

```text
works   a handler that sets one reminder: kept reminder 1
FAULT   a handler that cancels one reminder and sets another: kept reminder 1, dead letter 42601: cannot insert multiple commands into a prepared statement
FAULT   a handler that sets two reminders: kept none, dead letter 42601: cannot insert multiple commands into a prepared statement
FAULT   a handler that sets one, and creates an actor with an [ActorReminder]: kept none, dead letter 42601: cannot insert multiple commands into a prepared statement
```

All of them, three at a time, in about three minutes. It needs no shell script, so it should be the same on Windows, though it has only been run on Linux so far:

```sh
dotnet run run.cs
dotnet run run.cs -- reminders proto-contracts        # those whose path has one of these in it
dotnet run run.cs -- --wolverine 7.5.0 --verbose      # on another version, and with what each one says
```

There are also `--marten`, `--jasperfx`, `--bobcat`, `--critterwatch` and `--aspire`. The defaults are in [`Directory.Packages.props`](Directory.Packages.props): Wolverine 7.4.3, Marten 10.7.0, JasperFx 3.40.0, Bobcat 1.5.2, CritterWatch 2.2.0 and Aspire 17.0.2. The programs in `bobcat/` run the `critterstack` tool, whose version (1.0.0) is in [`dotnet-tools.json`](dotnet-tools.json).

To try a fix of your own, pack it with a version of its own into `local-packages/`, and pass that version:

```sh
dotnet pack src/Wolverine -c Release -p:Version=7.5.0-mine -o <this folder>/local-packages    # and the other Wolverine projects that the repro uses
dotnet run run.cs -- two-reminders --wolverine 7.5.0-mine
```

## Wolverine

| Program | Today | It should |
|---|---|---|
| [two-reminders](wolverine/two-reminders.cs) 🐘 ✅ | An actor's handler that changes two reminders always fails on Marten, with PostgreSQL's 42601 ([wolverine#7017](https://github.com/JasperFx/wolverine/issues/7017)) | save both |
| [overtaken-messages](wolverine/overtaken-messages.cs) 🐘 ✅ | After a slot moves to another node, new messages are handled before those that wait in its queue: 567 of 1,501 out of order ([wolverine#7020](https://github.com/JasperFx/wolverine/issues/7020)) | keep a group's order |
| [ejected-while-draining](wolverine/ejected-while-draining.cs) 🐘 ✅ | A node that stops cleanly is ejected as stale while a handler still drains, and another node runs the same message beside it ([wolverine#7021](https://github.com/JasperFx/wolverine/issues/7021)) | run it once |
| [frozen-leader](wolverine/frozen-leader.cs) 🐘 | The leader's process stands still without ending, so PostgreSQL keeps its leadership lock. No other node can lead: its actors, and those of a node that dies meanwhile, wait until it goes on or ends | let another node lead, as when a leader is killed, or at least warn that no node leads |
| [cascaded-message-discarded](wolverine/cascaded-message-discarded.cs) 🐘 | PostgreSQL is away for some seconds as a handler ends: the message it returned is dropped, and the one that caused it is marked Handled. This is Wolverine's documented default, so it has no issue | nothing: `opts.Durability.PersistOutgoingMessagesBeforeCompletion = true` keeps a dead letter |
| [actor-retry-shadows](wolverine/actor-retry-shadows.cs) 🐘 ✅ | An actor's built-in single retry comes before the application's own rule for `ConcurrencyException`, so a second conflict is a dead letter ([wolverine#7023](https://github.com/JasperFx/wolverine/issues/7023)) | go on to the application's rule |
| [inner-exceptions](wolverine/inner-exceptions.cs) | `OnInnerException<T>()` and `OrInner<T>()` look only at the first failure in an `AggregateException` | match any of them, as their documentation says |
| [empty-stream](wolverine/empty-stream.cs) | A handler that fails before it returns its stream, with a retry rule that matches: it isn't run again, and the caller of `StreamAsync` gets an empty stream and no error ([wolverine#7052](https://github.com/JasperFx/wolverine/issues/7052)) | run it again, as `InvokeAsync` does, or throw |
| [stream-from-an-actor](wolverine/stream-from-an-actor.cs) 🐘 | An event-sourced actor's handler returns an `IAsyncEnumerable<int>`: the stream itself is appended as an event, and the caller gets a serializer's error that names neither the actor nor the mistake ([wolverine#7053](https://github.com/JasperFx/wolverine/issues/7053)) | refuse it, with a message that names the handler |
| [ready-before-actors](wolverine/ready-before-actors.cs) 🐘 | The health checks say Healthy after 0.1 s, and a sharded actor takes its first message after 14.5 s ([wolverine#7027](https://github.com/JasperFx/wolverine/issues/7027)) | not be ready before that. On main it isn't, once `AddWolverineGlobalPartitions()` is added |
| [validate-after-commit](wolverine/validate-after-commit.cs) 🐘 ✅ | On an event-sourced saga or actor, an instance `Validate` runs after the events are saved. On the message that starts one, it is called on null ([wolverine#7022](https://github.com/JasperFx/wolverine/issues/7022)) | run before the handler |
| [finally-drops-messages](wolverine/finally-drops-messages.cs) ✅ | The messages that a middleware's `Before` returns are dropped when it also has a `Finally` ([wolverine#7032](https://github.com/JasperFx/wolverine/issues/7032)) | send them |
| [location-on-conflict](wolverine/location-on-conflict.cs) 🐘 ✅ | When `OnCommitFailed` answers 409, the answer keeps the `Location` of a thing that was not saved, with `CreationResponse` and `AcceptResponse` ([wolverine#7035](https://github.com/JasperFx/wolverine/issues/7035)) | leave it out |
| [then-handled](wolverine/then-handled.cs) ✅ | For an invoked message, Bobcat's `ThenHandled<T>()` passes though the handler threw, and `ThenHandled<T>(service)` fails though it worked ([wolverine#7033](https://github.com/JasperFx/wolverine/issues/7033)) | tell the two apart |
| [scheduled-delay](wolverine/scheduled-delay.cs) | `ThenMessageScheduled<T>(delay)` passes for a delay that is not the one it names | fail |
| [tracked-call-clock](wolverine/tracked-call-clock.cs) | A tracked session misses what an invoked message caused when the application's clock is ahead, so "nothing else happened" passes | see it |
| [expected-items-step-text](wolverine/expected-items-step-text.cs) | `ThenMatches` with `Expect.Exactly` names its step "the ExpectedItems matches" | name the items |
| [scaffold-on-an-actor](wolverine/scaffold-on-an-actor.cs) ✅ | `scaffold` writes a `[WriteModel]` endpoint for a slice on an actor, which appends past the actor's mailbox ([wolverine#7024](https://github.com/JasperFx/wolverine/issues/7024)) | write a handler on the actor, or warn |
| [event-model-says-publishes](wolverine/event-model-says-publishes.cs) ✅ | The Event Model lists the event that an actor appends as a published message too ([wolverine#7025](https://github.com/JasperFx/wolverine/issues/7025)) | list it as emitted |
| [help-scaffold](wolverine/help-scaffold.cs) ✅ | `help scaffold` stops with an exception ([wolverine#7034](https://github.com/JasperFx/wolverine/issues/7034)) | print the help |

### With contracts from a .proto file

| Program | Today | It should |
|---|---|---|
| [one-validate](wolverine/proto-contracts/one-validate.cs) ✅ | A `Validate` in a proto-first stub also runs in front of the stub's other calls, on a blank request, and refuses them ([wolverine#7028](https://github.com/JasperFx/wolverine/issues/7028)) | run for its own request type |
| [two-validates](wolverine/proto-contracts/two-validates.cs) ✅ | With two of them, one for each request type, the host does not start: CS0128 in the generated code. The same cause ([wolverine#7028](https://github.com/JasperFx/wolverine/issues/7028)) | start |
| [validate-on-a-service](wolverine/proto-contracts/validate-on-a-service.cs) ✅ | A `Validate` on a service class written by hand is never called ([wolverine#7030](https://github.com/JasperFx/wolverine/issues/7030)) | run, or refuse or warn at the start |
| [stub-override](wolverine/proto-contracts/stub-override.cs) ✅ | A stub's own override of a call is replaced by a generated one ([wolverine#7029](https://github.com/JasperFx/wolverine/issues/7029)) | run, or refuse or warn at the start |
| [correlation-id](wolverine/proto-contracts/correlation-id.cs) ✅ | A typed client sends one correlation id with every call, and not the calling message's ([wolverine#7016](https://github.com/JasperFx/wolverine/issues/7016)) | send the message's, as a code-first client does |
| [generated-class-as-message](wolverine/proto-contracts/generated-class-as-message.cs) | A generated class sent as a message with the default serializer loses its lists and gets the wrong side of a `oneof`, without an error ([wolverine#7026](https://github.com/JasperFx/wolverine/issues/7026)) | arrive whole, or fail. On main there is a warning |
| [empty-message](wolverine/proto-contracts/empty-message.cs) ✅ | With `UseProtobufSerialization()`, a message whose fields all have their default value is not received ([wolverine#7031](https://github.com/JasperFx/wolverine/issues/7031)) | receive it |
| [closed-stream](wolverine/proto-contracts/closed-stream.cs) | A client closes a server stream, which is how one that stays open ends: the server logs a warning with a stack trace, as for a handler that fails ([wolverine#7054](https://github.com/JasperFx/wolverine/issues/7054)) | log no warning |

## Marten

| Program | Today | It should |
|---|---|---|
| [queued-select](marten/queued-select.cs) 🐘 | SQL queued with `QueueSqlCommand` that returns a row, such as `select pg_notify(…)`, shifts the answers of the commands after it. A save that should throw a `ConcurrencyException` gives no error, and a save with an inline snapshot fails with an `InvalidCastException` ([marten#6502](https://github.com/JasperFx/marten/issues/6502)) | throw the `ConcurrencyException`, or refuse such SQL |

## JasperFx

Both are fixed in 3.40.0. `--jasperfx 3.38.2` shows them as they were.

| Program | Today | It should |
|---|---|---|
| [exit-code-with-urls](jasperfx/exit-code-with-urls.cs) ✅ | A host that fails to start ends with 0 when `--urls` is among its arguments ([jasperfx#1546](https://github.com/JasperFx/jasperfx/issues/1546)) | end with another code |
| [concurrent-writer-event](jasperfx/concurrent-writer-event.cs) ✅ | *A gap.* The Event Model's `SpecificationBody` has no place for an event that another writer saves while the act runs, though Bobcat can run such a spec ([jasperfx#1547](https://github.com/JasperFx/jasperfx/issues/1547)) | have one |

## Bobcat

All five are about `critterstack import-event-model`. Their boards are in [`bobcat/boards`](bobcat/boards).

| Program | Today | It should |
|---|---|---|
| [declared-fields-lost](bobcat/declared-fields-lost.cs) | An example in an earlier slice overrides the fields that a later slice declares: the identity is lost and the type is guessed ([bobcat#1021](https://github.com/JasperFx/bobcat/issues/1021)) | use the declaration |
| [empty-example-dropped](bobcat/empty-example-dropped.cs) | An example value that is empty is left out ([bobcat#1022](https://github.com/JasperFx/bobcat/issues/1022)) | keep it, or say so |
| [nothing-recorded](bobcat/nothing-recorded.cs) | A spec that expects nothing to be recorded is written without an outcome ([bobcat#1023](https://github.com/JasperFx/bobcat/issues/1023)) | write what it expects, or say so |
| [new-spec-left-out](bobcat/new-spec-left-out.cs) | A second import leaves out a new spec of a slice that was there before, and counts it ([bobcat#1024](https://github.com/JasperFx/bobcat/issues/1024)) | add it, or say so |
| [second-chapter-removes-first](bobcat/second-chapter-removes-first.cs) | With a board file for each chapter, importing the second advises to delete the first one's slices ([bobcat#1025](https://github.com/JasperFx/bobcat/issues/1025)) | say nothing of chapters that the file doesn't have |

## CritterWatch

The service and the console that two of these run are in [`critterwatch/Service`](critterwatch/Service) and [`critterwatch/Console`](critterwatch/Console).

| Program | Today | It should |
|---|---|---|
| [killed-node](critterwatch/killed-node.cs) 🐘 | "Last health check" of a node that was killed keeps starting over for most of a minute | show when the node was last heard from |
| [actor-history](critterwatch/actor-history.cs) 🐘 | After a clean stop, an actor's history misses about the last five seconds of what the node handled, and says that it is not partial | have them, or say that it is partial |
| [aspire-17](critterwatch/aspire-17.cs) | *A gap.* `AddCritterWatch<TProject>` can't be used from an Aspire 17 AppHost. `AsCritterWatch()` can | have a way that takes a path |

## How it is built

[`shared/Check.cs`](shared/Check.cs) prints the lines and decides the exit code. `Compare` is for what works today, and `Expect` for what doesn't. Each program says at its top what it shows. A program that needs others to run beside it builds them itself.
