---
date: 2026-12-12
slug: fix-harden-workspace-bundle-permissions-under-a-strict-umask-421
title: "fix: harden workspace bundle permissions under a strict umask (#421)"
summary: "`writeBundle` owns its output, so it sets explicit modes (`0755` on folders, `0644` on files) after writing. The bundle holds only published content, so making it world-readable exposes nothing."
kind: product
status: accepted
sequence: 2026-12-12T06:35:55.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/423; merge commit d10a46d47a68628818f9026094578d99347f3816"
---

## Context

The workspace publisher container reads the mounted bundle as a different user on Linux. Docker Desktop on macOS hides this because it maps ownership. #422 fixed only the top bundle folder. Everything inside still took its mode from the umask of whatever process wrote it, so a strict umask could still break publishing. Some bundles are written by this repository's own `writeBundle`. Others are supplied by callers through `--bundle`, and their contents may belong to another user, sit on a read-only mount, or contain symlinks that lead outside the bundle.

## Decision

`writeBundle` owns its output, so it sets explicit modes (`0755` on folders, `0644` on files) after writing. The bundle holds only published content, so making it world-readable exposes nothing. For a supplied bundle, `stage()` checks and does not fix. It walks the folder with `lstat`, does not follow symlinks, and stops before any docker call on the first path that is not readable by other users, naming the path and the mode it needs. The top-folder `o+rx` from #422 stays, because downstream users have already been told about it. Rejected alternative: chmod the supplied bundle recursively. It could fail with `EPERM` on files owned by others or `EROFS` on read-only mounts, and could change modes outside the bundle through symlinks.

## Consequences

Bundles that `workspace:publish` builds itself publish under any umask. A caller-supplied bundle with restrictive inner modes now fails quickly with a clear message instead of failing inside the container, and the caller must fix the modes. Windows skips the check. Not yet tested against a real Linux publisher container.

---

AI-Fingerprint: sha256:1daa70a3f279

🤖 Generated with [Claude Code](https://claude.com/claude-code)
