<!--
SPDX-FileCopyrightText: Copyright (c) 2009-2027 TRUMPF Laser GmbH, authors: C-Labs, Hyviva
SPDX-License-Identifier: MPL-2.0
-->

# C-DEngine log ID bands

Log IDs identify log call sites. Assign a distinct ID from the band for the source area when adding a C-DEngine log entry. The ranges below are inclusive and apply to engine-generated IDs in `src/C-DEngine`.

| ID band | Source area |
| --- | --- |
| 0-99 | Engine host, base engine, and other files directly under `C-DEngines` |
| 100-199 | `C-DBaseClasses` and `C-DViewModels` |
| 200-299 | `C-DM` |
| 300-399 | `C-DSecurity` |
| 400-499 | Not allocated by this scheme |
| 500-999 | `C-DCommunication` |
| 1000-1999 | `C-DEngines/C-DContentService` |
| 2000-2999 | `C-DEngines/C-DNMIService` |
| 3000-3999 | `C-DEngines/C-DStorageService` |
| 4000-4999 | `C-DEngines/C-DThingService` |

## Assigning IDs

- Choose an unused ID in the appropriate band; check existing calls and reserved ranges before assigning it. Include wrapper calls such as `WriteLog` and `LogStoreFailure`, not just direct `WriteToLog` calls.
- `WriteToLog` has overloads with the ID in different argument positions. ID `0` is also the default for an overload, and `TheThing.SetMessage` uses `0` to mean no system-log entry. Prefer nonzero IDs for new entries.
- Logging wrappers and APIs that accept an ID from their caller forward that ID; they do not have a fixed ID of their own. Caller-supplied IDs, including those from plugins, are not guaranteed to follow these bands.
- The allocation describes intended IDs, not an automatic runtime enforcement or a guarantee about IDs supplied by other applications or plugins.

## Communication sender-type reservations

`C-DCommunication/cdeQueuedSender/cde_QueuedSender.cs` derives route-connection log IDs from the sender type. The following ranges are reserved for these calculated IDs and must not be assigned to other call sites:

| Reserved IDs | Use |
| --- | --- |
| 860-879 | Route connected: `860 + (int)senderType` |
| 880-899 | Route disconnected: `880 + (int)senderType` |

If sender types are extended beyond these reservations, revise the allocation before using the additional values.
