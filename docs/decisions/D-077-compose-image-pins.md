---
id: D-077
status: implemented
date: 2026-12-11
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Single source of the database image pins for tests, samples, benchmarks and local servers"
supersedes: []
superseded-by: []
amends: [D-033]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-077 -- Database image pins in the Compose file

## Context and Problem Statement

D-033 made the fixtures read their pinned images from the `FROM` lines of
`docker/database-images.Dockerfile`. `docker/compose.yml` built its local
servers from the stages of that file with `build.target`, one profile per
stage. A service built that way produces a locally built image per Compose
project that stays after `docker compose down`, and its container reports the
local name instead of the pin. With one profile per service,
`docker compose down --volumes` leaves a server started by name and its volume
in place.

## Decision Drivers

- One file holds every image reference; no copy in code, contracts or docs.
- A local server runs exactly the pinned image and leaves no built image.
- `docker compose down --volumes` removes every container and volume.
- Dependabot proposes digest updates for the one file.

## Considered Options

- Pins as the `image:` of each Compose service, read by the fixtures
- Keep the FROM-only Dockerfile and build the Compose services from it

## Decision Outcome

Chosen option: "Pins as the `image:` of each Compose service, read by the
fixtures", because the pinned image then runs unchanged in every consumer and
a single command cleans up.

`docker/compose.yml` declares one service per supported engine line, named
like its test target, with the image as tag and index digest on a single
`image:` line, and without profiles or `build`. The tests, samples and
benchmarks embed the file and read the image of their service from it.
`docker/database-images.Dockerfile` is removed, and Dependabot uses the
`docker-compose` ecosystem for `/docker`.

### Consequences

- Good, because local servers and Testcontainers start the same pinned image.
- Good, because a Dependabot pull request changes one file.
- Bad, because the fixtures parse a restricted Compose layout instead of
  general YAML; a service with `build` or an unpinned image is rejected.

### Confirmation

- `GraphDatabaseImagesTests`: the embedded `docker/compose.yml` resolves all
  fourteen services; comments, other keys and nested keys are ignored;
  duplicate services, `build`, missing, repeated, unpinned or malformed images
  and empty files are rejected; the result is read-only.
- `docker compose -f docker/compose.yml config` accepts the file and lists the
  fourteen services.

## Pros and Cons of the Options

### Pins as the `image:` of each Compose service, read by the fixtures

- Good, because no image is built locally.
- Good, because the file is the only place to review a pin.
- Bad, because the fixture parser depends on the documented Compose layout.

### Keep the FROM-only Dockerfile and build the Compose services from it

- Good, because the fixture parser reads one line per image.
- Bad, because every local server leaves a built image behind.
- Bad, because cleaning up requires the profile of each started service.

## More Information

The layout the fixtures read is: each service a key indented by two spaces
under `services:`, and its image a single `image:` line indented by four
spaces, without quotes, anchors or variables.

### Re-evaluation Triggers

- A service needs a built image, for example with server extensions.
- The fixtures need data from Compose beyond the image.

### Decision History

- 2026-12-11: Decision recorded with status accepted.
- 2026-12-11: Status changed from accepted to implemented.

### Implementation References

- [compose.yml](../../docker/compose.yml)
- [GraphDatabaseImages.cs](../../tests/Shared/Containers/GraphDatabaseImages.cs)
- [GraphDatabaseImagesTests.cs](../../tests/Doka.EntityFrameworkCore.Graph.MySql.Tests/Bootstrap/GraphDatabaseImagesTests.cs)
- [Database images](../../docker/README.md)

### Sources

- No external sources; repository evidence only.
