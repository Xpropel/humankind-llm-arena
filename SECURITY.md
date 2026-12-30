# Source release checks

## What can be published

Include project source code, build definitions, necessary synthetic tests, reviewed field and routing catalogs, documentation and templates with placeholder values. Review the provenance and contents of new file types before updating both the [ignore rules](.gitignore) and the [source checker](tools/verify_source.cjs).

## What stays private

- Keep provider addresses, credentials, sign-in caches, OAuth codes, cookies, accounts, private keys and certificates outside the checkout. Use placeholder addresses only. Check commit text and annotated tags as well as source files.
- Exclude game installations, managed assemblies, BepInEx, Harmony, asset bundles, third-party binaries and decompiled copies.
- Exclude saves, snapshots, automatic saves, replays, scenario manifests, screenshots, match seeds and unfiltered player or spectator views.
- Exclude model requests, raw answers, reasoning, logs, diagnostic bundles, build directories and archives. Reproduce problems with small synthetic inputs.

## Before a release

1. Review each path and stage it explicitly. Never force-add ignored files. Inspect the names and full contents of the index, including changes to the checker itself.
2. Verify that the authorized destination is the public repository `Xpropel/humankind-llm-arena`. Use a complete checkout. Inspect file names, commit messages, author and committer addresses and annotated tags. Use GitHub noreply addresses. All branches must be safe before being shared.
3. Run the index check. After creating the local commit and annotated tag, check the entire reachable history and object database. Stop if a check fails, a finding remains unresolved, the remote branch advances or the tag exists with a different target. Retain local evidence for review.
4. Push only a fast-forward of `main` and the new annotated tag, atomically when supported. Never force-push, overwrite a tag, disable certificate verification or put a credential in a remote URL.
5. Read the repository visibility, branch commit, peeled tag target and complete tree back from GitHub. Compare them with the verified local release before recording success.

```powershell
git diff --cached --stat
git diff --cached
node tools/verify_source.cjs
node tools/verify_source.cjs --history
git fsck --full --strict --no-dangling
```

The source checker reads Git objects. It rejects paths outside the allowlist, links, binary data, unexpected sizes, common credential formats and unsafe example settings. Diagnostics identify locations without printing matched values. Manual review is still needed for project-specific information. The history scan omits uncommitted changes. Reviewing only a diff summary cannot verify file contents.

If a real credential is discovered, stop sharing immediately. Arrange revocation or rotation with the provider and assess previous exposure. Consult the repository owner before rewriting shared history. Report only the sanitized location and reproduction conditions.
