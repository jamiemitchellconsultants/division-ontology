---
feature: 198
slug: generalise-impact-assessment
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Assess the impact of a change

Use **Impact** in the workspace to find what a policy, process or system change could affect. Architects can also work from a clone of the division repository using the command line. Readers can search, trace, draft, preview, download and open shared assessments. Saving, editing and starting from an earlier saved assessment require `ManageKnowledgeGraph`.

## Find leads

On the **Impact assessment** page, enter a **Change request description** and select **Search**. A lead shows its source, node IRI, source commit, how it matched and why it is supported. A supported lead has a reviewed C4 mapping or verified evidence. An assertion can support both its subject and its object. Unsupported leads remain visible and cannot be chosen as trace starts. Use **Load more** to get up to 100 more leads at a time.

## Trace impact

Select supported leads and choose **Trace impact**. Read each path in order. Each step shows the endpoints, the direction taken and the assertion, reviewed link or C4 binding that supports the step. A multi-step path shows the intermediate nodes.

- The pinned relationship master list determines which way impact can travel. A relationship listed as carrying no impact is counted under relationships not followed. An unlisted relationship has unknown impact and appears in the gaps. If there is no list, paths follow assertions from subject to object and include `no-relationship-master-list`.
- A pair of steward-reviewed `exact` links to the same shared term lets a path cross sources in either direction. A `specializes` link can be followed from general to specific. The crossing shows both links and the catalog commit. Equal labels alone give no crossing. An `unlinked-term` or `specialization-boundary` gap explains where the trace stops. Reviewed C4 bindings show their identity evidence and registry commit.
- A trace shows up to 500 paths. If you see `paths-truncated`, select fewer starts and trace again. If you use the API or command line, you can also reduce the depth. The supported depth range is 1 to 6.

## Read evidence

An exported Confluence page shows its title, original address and cited lines from the pinned source commit. When a page title or address is unavailable, use the file path and given lines and check for `page-metadata-missing`. When the lines cannot be read, the screen retains the citation and shows `evidence-text-unavailable`.

Code and ordinary document citations show the path, line range, commit, role and cited lines in the signed-in workspace. Downloaded Markdown prints the cited lines of exported Confluence pages. It includes the other citations as references. Review an export before sharing it because it can include source page text.

## Draft, preview and export

1. After tracing, enter the **Change request id** and choose **Start assessment**.
2. In **Leads**, confirm relevant starts. To reject a start, enter a **Reason for rejecting** and select **Reject**. Your choice records an assessment judgement.
3. Under **Likely impacts**, choose an **Impacted node**, select one or more paths that reach it, select their supporting evidence, and give a reason. If a chosen step arrives at the node through a reviewed-link crossing, the two links and catalog commit can support the impact on their own. Select **Add likely impact**.
4. Under **Unresolved gaps and questions**, enter a gap code and reason, then choose **Add gap**. The assessment also carries relevant search and trace gaps and the snapshot's coverage gaps. Keep the reasons when sharing your findings.
5. Choose **Preview** and check the output. Use **Download Markdown** to keep a copy. Changes to the draft withdraw the preview until you generate it again.

To add a trace on the same snapshot, follow **Search and trace impact for this assessment**, trace a new selection and choose **Use these paths in assessment**. An assessment can cite up to five traces, each with up to 20 starts. Choose fewer leads and repeat a trace that exceeds 20 starts. Start another assessment when you need more than five traces.

A draft lives in the browser. If the snapshot changes, the next draft action reports the change and discards the draft. A Markdown file already downloaded stays available. A reader without the manage role can keep working in the draft and download the preview.

## Save, share and revise

If you have the manage role, choose **Save** to get a stable assessment link. The saved page shows the author, time, request, leads, likely impacts, paths, evidence and gaps. Share the link with another signed-in reader. Use **Assessments** to browse saved work newest first by request id, author, time and snapshot. **Load more** fetches the next page of up to 50 records.

The **Pins** section shows the catalog commit, source commits, relationship master list identity and any C4 registry commit and digests. While that snapshot is active, managers can choose **Edit**. Readers can open **History** and choose **Show version** to see what was saved, who edited it and when. **Load more versions** fetches the next page of up to 50 revisions. An assessment records findings and has no approval or sign-off state.

After a new snapshot is activated, an earlier assessment opens with a banner and its original content, citations and excerpts. It cannot be edited. A manager can choose **Start a new assessment from this one** to copy the request id and description onto the active snapshot. Confirm leads and trace again. The saved successor includes a **Started from** link.

## Use the command line and C4 views

Use Node and the SDK pinned in [`runtime/global.json`](../../../runtime/global.json). Commands take `--catalog-commit`, `--registry-commit` and an `--output` path outside every repository. To cite code you inspected, also pass `--checkout source-id=path` for that source only: a clean checkout at its recorded commit. The first call builds the CLI under `.cache/impact-cli/`. The cache key follows the engine sources.

| Task | Command and additional arguments |
| --- | --- |
| Search leads | `npm run c4 -- search --query 'change description'` or use `--exact-iri` in place of `--query`. |
| Trace | `npm run c4 -- paths --start 'source-id=node-iri' --max-depth 4` |
| Draw a C4 view | `npm run c4 -- view --level context --focus 'source-id=node-iri'`. The other levels are `container`, `component` and `code`. |
| Create the assessment record | `npm run c4 -- assessment-init --request-id CR-42 --description-file /absolute/path/to/description.txt` |
| Render the completed record | `npm run c4 -- assessment-render --input /absolute/path/to/assessment.json` |
| Render separate feedback | `npm run c4 -- feedback-render --input /absolute/path/to/feedback.json --assessment-file /absolute/path/to/assessment.json` |

After `assessment-init`, enter your name in `assessor`, record the confirmed and rejected leads, and add likely impacts and unresolved questions. Use the node keys, path ids and evidence IRIs from the pinned trace. If you used a trace other than the default depth-4 trace from the confirmed leads, list its starts and depth in `traces`. Keep the generated `pins` unchanged. [Example completed record](../../../test/impact-corpus/confluence/inputs/007/assessment-input.json).

An unmapped focus gives `no-c4-mapping` on a C4 view. A mapping at the wrong level gives `unsupported-focus`. You can still search for and trace impact from an unmapped node if verified evidence supports it. The workspace and command line export identical Markdown for the same assessment record and pins. If a record's catalog, master list or registry differs from your input, restore the pinned inputs before rendering again. [C4 command examples](../c4-diagrams-from-source-knowledge-graphs/05-runbook.md).
