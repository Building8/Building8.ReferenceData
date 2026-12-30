# 1. Reference contracts and explicit registration

Accepted. The six libraries share contracts in Abstractions. Only the two executables compose the storage provider and concrete adapters. The CSV example must work through the same registration, projections and query code. Keep discovery and source-specific review in the adapter. A parsed payload becomes a JSON element at the generic boundary. This keeps strong models local and avoids a type switch per dataset. Project graph tests protect this dependency direction.
