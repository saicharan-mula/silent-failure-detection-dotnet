# When checkout returns 200

A deterministic fault-injection lab for ASP.NET Core, EF Core, SQLite and OpenTelemetry. Compare a status alarm with three progressively stronger business checks. No external accounts, containers or live payments. Use only synthetic data.

![Checkout topology](figures/architecture.png)

## Run from the directory containing Lab.csproj

Use the .NET 10 SDK, Python 3.10+ and network access to NuGet for the first restore. A free ephemeral loopback port and a writable temporary directory are required. Run one instance per checkout of this repository.

```sh
dotnet restore --locked-mode
dotnet run -c Release --no-restore
python3 verify.py
```

On Windows use `py -3 verify.py` for the last step. Leave Python assertions enabled. The process starts and stops Kestrel itself. GitHub Actions runs these steps on Linux. The optional Graphviz sources render with e.g. `dot -Tpng -Gdpi=220 figures/prices.dot -o figures/prices.png`.

## Evidence and controls

- Program.cs hosts four HTTP routes in one process. SQLite stores intent, order, capture and stock separately. The harness reads back committed records and models visibility at logical ages 0, 3, 5, 9 and 10 seconds. The 503 probe uses ID 0, outside the experiment. A custom processor counts checkout spans. It checks for an explicit error status on the probe.
- Checks.cs has no access to the injected mode. A case is positive if the fixture specifies a permanent defect. A late order visible by age 10 is a negative. Every age is a fresh one-shot decision evaluated against that final label. No averaging across ages.
- out/cases.csv records observed values in cents, blank for missing, stock as total units. List price is a trusted fixture input. visibleAt is a synthetic order visibility time. The expected row count per order and payment is at most one in these fixtures. SingleOrDefault intentionally fails on duplicates there. Stock replays are supported.
- out/results.csv contains true positives, false positives, false negatives and true negatives. verify.py checks every observation against a separate fixture specification and all matrices against explicit expectations, then compares both files to evidence/. Compare a new implementation before updating snapshots.
- The actual scenario mix is deliberately artificial. The policy assumes one unit, universal 10% eligibility, integer cents divisible by ten, no taxes, split captures, returns or cancellations. No time, reliability or population inference is intended.

![Two distinct pricing defects](figures/prices.png)

## Try a regression

Temporarily change the last return in Checks.cs to `return false;`. Rerun the last two commands. The policy row should lose 100 detections at age 10 and verification should fail. Restore the original line before using the reference results. To test a boundary, change the visibility comparison from <= to < and inspect ages 3 and 9.

## Where the design breaks

A missing intent, a corrupted list price or an incorrect eligibility rule shared with the checker can evade detection. Check provider captures in reverse against the intent population. In production, use versioned policy inputs, source completeness watermarks and explicit handling for unknown states. This lab never issues compensation.
