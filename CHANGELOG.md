Reaparr Changelog

## [1.1.1](https://github.com/Reaparr/Reaparr/compare/v1.1.0...v1.1.1) (2027-01-02)


### Bug Fixes

* **WebAPI:** Discard buffered episodes after Plex confirms a tail deletion ([6506c66](https://github.com/Reaparr/Reaparr/commit/6506c668cbd802342185482d6b395585b546dae8))
* **Web-UI:** Keep library sync progress still at zero percent ([857bf5e](https://github.com/Reaparr/Reaparr/commit/857bf5e672cd7d0396c3610123a556f2c54286d2))
* **WebAPI:** Keep the first paging failure on the per-inventory reader ([c3d6bfe](https://github.com/Reaparr/Reaparr/commit/c3d6bfea06c1dbf5772fdb152c30d5335cf62400))
* **Web-UI:** Limit hover overlays to poster images ([3c06bbc](https://github.com/Reaparr/Reaparr/commit/3c06bbcfa3c78c2d2bcbc8c20af33b9b6aa754d7))
* **Web-UI:** Match Server Libraries order to the server drawer ([4b09511](https://github.com/Reaparr/Reaparr/commit/4b095113dde491bdad78c9a34a85b45d836d9acc))
* **WebAPI:** Persist the validated Plex subscription when creating accounts ([1817a69](https://github.com/Reaparr/Reaparr/commit/1817a69e0277b4cf13b9d67c4da91541ee0e8036))
* **WebAPI:** Preserve episode inventory growth across prefetched pages ([ef9382d](https://github.com/Reaparr/Reaparr/commit/ef9382d107b659aa51a8e42816c85a1698f806b1))
* **Web-UI:** Reveal poster actions on keyboard focus ([200fbe5](https://github.com/Reaparr/Reaparr/commit/200fbe5140aae8d2e0dde5bbb96b03d0228b5033))


### Performance Improvements

* **WebAPI:** Adapt episode paging to Plex responses and clear disabled library syncs ([884bb8a](https://github.com/Reaparr/Reaparr/commit/884bb8a11a3a4a88cf8b1bf2e56124b652133540))

## [1.1.1-dev.1](https://github.com/Reaparr/Reaparr/compare/v1.1.0...v1.1.1-dev.1) (2027-01-02)


### Bug Fixes

* **WebAPI:** Discard buffered episodes after Plex confirms a tail deletion ([6506c66](https://github.com/Reaparr/Reaparr/commit/6506c668cbd802342185482d6b395585b546dae8))
* **Web-UI:** Keep library sync progress still at zero percent ([857bf5e](https://github.com/Reaparr/Reaparr/commit/857bf5e672cd7d0396c3610123a556f2c54286d2))
* **WebAPI:** Keep the first paging failure on the per-inventory reader ([c3d6bfe](https://github.com/Reaparr/Reaparr/commit/c3d6bfea06c1dbf5772fdb152c30d5335cf62400))
* **Web-UI:** Limit hover overlays to poster images ([3c06bbc](https://github.com/Reaparr/Reaparr/commit/3c06bbcfa3c78c2d2bcbc8c20af33b9b6aa754d7))
* **Web-UI:** Match Server Libraries order to the server drawer ([4b09511](https://github.com/Reaparr/Reaparr/commit/4b095113dde491bdad78c9a34a85b45d836d9acc))
* **WebAPI:** Persist the validated Plex subscription when creating accounts ([1817a69](https://github.com/Reaparr/Reaparr/commit/1817a69e0277b4cf13b9d67c4da91541ee0e8036))
* **WebAPI:** Preserve episode inventory growth across prefetched pages ([ef9382d](https://github.com/Reaparr/Reaparr/commit/ef9382d107b659aa51a8e42816c85a1698f806b1))
* **Web-UI:** Reveal poster actions on keyboard focus ([200fbe5](https://github.com/Reaparr/Reaparr/commit/200fbe5140aae8d2e0dde5bbb96b03d0228b5033))


### Performance Improvements

* **WebAPI:** Adapt episode paging to Plex responses and clear disabled library syncs ([884bb8a](https://github.com/Reaparr/Reaparr/commit/884bb8a11a3a4a88cf8b1bf2e56124b652133540))

# [1.1.0](https://github.com/Reaparr/Reaparr/compare/v1.0.0...v1.1.0) (2027-01-01)


### Bug Fixes

* **WebAPI:** Accept a single Plex profile review language ([b583011](https://github.com/Reaparr/Reaparr/commit/b58301175b65af40f27bafcc9b7013a9c5433b44)), closes [#785](https://github.com/Reaparr/Reaparr/issues/785)
* **WebAPI:** Accept confirmed Plex page boundaries after duplicate rows and diagnose empty pages ([634bf62](https://github.com/Reaparr/Reaparr/commit/634bf62f93f3afa235ddc5817824f612f66a4b4e))
* **WebAPI:** Accept indentless YAML step lists without crossing sibling keys ([42da6bb](https://github.com/Reaparr/Reaparr/commit/42da6bbe828603711d1492db640b4e3fc0b7d3d0))
* **WebAPI:** Accept numeric Plex TV credits marker preferences ([0ef8a57](https://github.com/Reaparr/Reaparr/commit/0ef8a578b99659109c96197c0d83833984e578ba))
* **WebAPI:** Accept quoted numeric fields in Plex transcode decision payloads ([43881e3](https://github.com/Reaparr/Reaparr/commit/43881e3afcc6b014bf983b54ddbe20e827b96092))
* **WebAPI:** Accept tri-state credits marker preferences across Plex metadata models ([0aacf18](https://github.com/Reaparr/Reaparr/commit/0aacf18230af90ad522722864bc24b2940927e50))
* **WebAPI:** Align download previews and task generation with media selections ([7f4eafa](https://github.com/Reaparr/Reaparr/commit/7f4eafa1ec0411ae72a2cda08f71037143e32fcd))
* **WebAPI:** Align media enrichment and stream mapping with nullable inputs ([5b36a99](https://github.com/Reaparr/Reaparr/commit/5b36a996aea8013d941eab7c77864cba887e2d40))
* **WebAPI:** Align Plex validation responses with gateway timeout mapping ([f24b047](https://github.com/Reaparr/Reaparr/commit/f24b0479245ea1fdf2696baab958be75ceea6078))
* **Web-UI:** Align the Analytics toggle with other settings and add localized help ([7ac0fae](https://github.com/Reaparr/Reaparr/commit/7ac0fae996652167a54f07d1f0f6de4eb254b0a8))
* **WebAPI:** Apply episode selectors consistently across Torznab searches ([c47f017](https://github.com/Reaparr/Reaparr/commit/c47f0173b5a5dc3e8fa3ff17718c932f968d5295))
* **WebAPI:** Avoid capturing disposable download attempts in callbacks ([897ca14](https://github.com/Reaparr/Reaparr/commit/897ca14084d9ef42b099f7bc97596b922b103a1d))
* **WebAPI:** Avoid modified closure warning in music library comparison ([9ac97d8](https://github.com/Reaparr/Reaparr/commit/9ac97d80a15cedc0c7ca1f0059802332cd9eebe2))
* **WebAPI:** Back off stalled download retries until progress or manual requeue ([71f2eab](https://github.com/Reaparr/Reaparr/commit/71f2eab7e7d553c01c148a2180e3b83559010280))
* **WebAPI:** Batch comparison lookups below SQLite parameter limits ([054ef79](https://github.com/Reaparr/Reaparr/commit/054ef79acddcc9b4d041a22f587b5e52e8e64150))
* **WebAPI:** Batch owned comparison and filtered navigation lookups below SQLite limits ([b2d7f28](https://github.com/Reaparr/Reaparr/commit/b2d7f28243d65551dbca2befb1a464745ce038ab))
* **WebAPI:** Batch remaining media metadata and TV comparison ID queries ([9096b02](https://github.com/Reaparr/Reaparr/commit/9096b026d4090eb4e198dcdb44b92523cd2b0896))
* **WebAPI:** Bind fork runs without PR membership to the head repository ([267834c](https://github.com/Reaparr/Reaparr/commit/267834c88c380ebdf60770efb56d246d33d6af92))
* **WebAPI:** Bind Quartz cancellation to the scheduled sync admission ([c0f641a](https://github.com/Reaparr/Reaparr/commit/c0f641a2f504694677d04aba577045c3324dbbaa))
* **WebAPI:** Block scheduler startup when interrupted downloads cannot recover ([f200d7c](https://github.com/Reaparr/Reaparr/commit/f200d7cb930b1798baf739af08683fc66dcffdd3))
* **WebAPI:** Bound diagnostic stack matching and name the method capture ([a57f0d8](https://github.com/Reaparr/Reaparr/commit/a57f0d8fa7069b3eec2a8920a2d21e72889fc40b))
* **WebAPI:** Bound Unix desktop relaunch paths and bind the listener once ([b18efc0](https://github.com/Reaparr/Reaparr/commit/b18efc0705b49f7c59874d590558485a6b880fcc)), closes [#786](https://github.com/Reaparr/Reaparr/issues/786)
* **Web-UI:** Cancel pending log requests when LiveLogViewer unmounts ([13bb244](https://github.com/Reaparr/Reaparr/commit/13bb244b3616236e5567ced48bf0a506e931e7f1))
* **WebAPI:** Cancel superseded TV comparisons without reporting job failures ([5905eab](https://github.com/Reaparr/Reaparr/commit/5905eab36373dd3ee11f8de750ec7c76db29bb72))
* **WebAPI:** Capture Result.Try caller locations in exceptions ([629e93b](https://github.com/Reaparr/Reaparr/commit/629e93bc64a2cf8d395c4a1b3b2057d6f7712a37))
* **WebAPI:** Check staging space and cover direct download output conflicts ([34323b0](https://github.com/Reaparr/Reaparr/commit/34323b032fa3f322517372f2d0827b90011d7f41))
* **WebAPI:** Classify DASH 404 responses as source unavailable ([dbb0051](https://github.com/Reaparr/Reaparr/commit/dbb005183dd0e45aa3114ba25f70a482f3bf2910))
* **WebAPI:** Classify interrupted Plex connections as server unreachable ([9c5bdb8](https://github.com/Reaparr/Reaparr/commit/9c5bdb858701dfa2557de81bbb35ecd68f67faf6)), closes [#792](https://github.com/Reaparr/Reaparr/issues/792)
* **WebAPI:** Clean shared staging files for jointly deleted paused moves ([a4a1064](https://github.com/Reaparr/Reaparr/commit/a4a10649539408bbcb04420c658c2687d79649aa))
* **WebAPI:** Clear a queued full refresh when the user cancels it ([1c86e50](https://github.com/Reaparr/Reaparr/commit/1c86e50fea01c086ff73634b0127e1a631a42bdf))
* **Web-UI:** Clear genre filters when switching between music and video ([42b92a0](https://github.com/Reaparr/Reaparr/commit/42b92a0bcac745967f1e4700e2e6cbdb1c0fc762))
* **Web-UI:** Coalesce server schedule transition refreshes and reconcile concurrent updates ([f0afe29](https://github.com/Reaparr/Reaparr/commit/f0afe2978c9c065b4bddbe5dede3b9a1055df60a))
* **WebAPI:** Commit movie and episode tasks with their queue logs ([354043e](https://github.com/Reaparr/Reaparr/commit/354043e8a8686fd48040a6cf676ca4f44600ad78))
* **WebAPI:** Compare normalized download and destination roots ([45d2cff](https://github.com/Reaparr/Reaparr/commit/45d2cff567796892030d8f3cad4315e381e8f802))
* **WebAPI:** Compare only the first schedule row for each server ([e505592](https://github.com/Reaparr/Reaparr/commit/e505592d121088df43cb7cf08705e1e74394de81))
* **WebAPI:** Complete comparison cleanup before pending sync reads ([e9e6fb1](https://github.com/Reaparr/Reaparr/commit/e9e6fb128aa32ad27073abc9f49449099c24f1ec))
* **Web-UI:** Confirm successful server inspection requests ([db208d5](https://github.com/Reaparr/Reaparr/commit/db208d53690e948e6c096fc4bbe0b94340a53a97))
* **Web-UI:** Correct log filter indentation ([43b517a](https://github.com/Reaparr/Reaparr/commit/43b517aeb0933fcb4290b77ed2461beb1f6634a7))
* **WebAPI:** Count verified Direct download bytes when progress arrives late ([471e3c8](https://github.com/Reaparr/Reaparr/commit/471e3c814ddc51af0f76c820bcec07d07d58aedd))
* **WebAPI:** Decline invalid CORS origins without throwing ([f711400](https://github.com/Reaparr/Reaparr/commit/f711400dcd6ae020e77ea172d0b2f7b4f8e472ff)), closes [#787](https://github.com/Reaparr/Reaparr/issues/787)
* **WebAPI:** Decode quoted skill names before checking references ([0b4ba8d](https://github.com/Reaparr/Reaparr/commit/0b4ba8dea3ea129b3d2cc1458e0a552c40709330))
* **WebAPI:** Defer move alerts until automatic retries stop ([db0f27b](https://github.com/Reaparr/Reaparr/commit/db0f27bc63e59248f53b2aab401d7050eb37b115))
* **WebAPI:** Detect empty integration schemas after SQLite opens the file ([ea30cc5](https://github.com/Reaparr/Reaparr/commit/ea30cc5ac9acafaa3df2a39ee9acbbcbb5128f4e))
* **WebAPI:** Detect HTTP/2 and secondary GitHub rate limits in Velopack updates ([524fd03](https://github.com/Reaparr/Reaparr/commit/524fd03be15e508a511dc2d3a56dae7702759695))
* **WebAPI:** Disambiguate download origin telemetry keys ([d686591](https://github.com/Reaparr/Reaparr/commit/d686591cf7efd1b1fb95cbb07f9066aaae6d7b80))
* **WebAPI:** Distinguish download probe timeouts from caller cancellations ([3da0452](https://github.com/Reaparr/Reaparr/commit/3da045261797e4c7406cf2d5d8add17eed4c6258))
* **WebAPI:** Distinguish download retries from actionable failures and successful recovery ([6889246](https://github.com/Reaparr/Reaparr/commit/6889246837f3d0bb7a7aea2bd77c662ae095f61d))
* **WebAPI:** Distinguish GitHub rate limits from desktop update failures ([6f9530d](https://github.com/Reaparr/Reaparr/commit/6f9530dfd69d6ef9ef1d321a22edc950c1f37316))
* **Web-UI:** Distinguish masked server clocks from confirmed timezone fallback ([22457f4](https://github.com/Reaparr/Reaparr/commit/22457f4dabf6ae11f150210847cc26778de6b405))
* **WebAPI:** Distinguish retained jobs from missing CI reports ([dd54e12](https://github.com/Reaparr/Reaparr/commit/dd54e1294480954bee9bd0627560844786010d8d))
* **Web-UI:** Distinguish unsynced and failed libraries from empty libraries ([6dbcd6c](https://github.com/Reaparr/Reaparr/commit/6dbcd6c1d8e1054ce56908e12b3db5f6846e5d60))
* **WebAPI:** Download Plex files with an account authorized for their library ([a8d27e9](https://github.com/Reaparr/Reaparr/commit/a8d27e97caf50b809ef11ca10707f343e1c38b25))
* **WebAPI:** Emit the last PR snapshot when GitHub reads fail ([1508c49](https://github.com/Reaparr/Reaparr/commit/1508c49bc4926c44bc84678c5dec6ab827c3fc64))
* **WebAPI:** Enforce media query boundaries across library types ([4a0a796](https://github.com/Reaparr/Reaparr/commit/4a0a796fec98037c6704224f83e0f79d93e918ff))
* **WebAPI:** Enforce Plex connection validation and check outcomes ([fd9cc40](https://github.com/Reaparr/Reaparr/commit/fd9cc40505de7225c2828950d677d75214fb13a4))
* **WebAPI:** Enforce remaining budget across retries after a Plex Retry-After wait ([73abc04](https://github.com/Reaparr/Reaparr/commit/73abc0438e4a780e3f01d38a0ded16f955f2e5a5))
* **WebAPI:** Enforce server ownership and connection scope ([4733abe](https://github.com/Reaparr/Reaparr/commit/4733abe3088e5fc1fd498476be7239df2463c77c))
* **WebAPI:** Enhance logging for download progress with contextual information ([399bd18](https://github.com/Reaparr/Reaparr/commit/399bd189b4ca87280c485e1e9973544726c0e144))
* **WebUI:** Enhance parameter redaction to include search and path parameters ([804adfa](https://github.com/Reaparr/Reaparr/commit/804adfa25fad3b997d340d1cebbe583f29f52b4c))
* **WebAPI:** Enhance SPA static file handling with cache control for HTML and Nuxt assets ([f12b68d](https://github.com/Reaparr/Reaparr/commit/f12b68d960ccaf05cd8cedd5690a966cf7571cef))
* **WebAPI:** Evaluate historical fixture costs against current verified shards ([8d35549](https://github.com/Reaparr/Reaparr/commit/8d3554995b3f96de12071616b0852d202df0b67e))
* **WebAPI:** Exclude owned servers from automated searches and grabs ([b5abb5e](https://github.com/Reaparr/Reaparr/commit/b5abb5ecde15f38da05bbb63c9f0789406f71ab3))
* **WebAPI:** Exclude retained jobs from rerun timing ([5113e10](https://github.com/Reaparr/Reaparr/commit/5113e10b41e1035de91d2db7700537885a10ba88))
* **Web-UI:** Exclude search text, filter values and bulk task IDs from usage events ([026b6d3](https://github.com/Reaparr/Reaparr/commit/026b6d3d1b02ece26ea226cd5f88a17b5a5d5abd))
* **Web-UI:** Expect only eager startup requests during recovery ([4a635d3](https://github.com/Reaparr/Reaparr/commit/4a635d3fd01c7b98920c91abdab1aa74cf8dc084))
* **Web-UI:** Explain unconfirmed download actions and paused server starts ([b9ff3fa](https://github.com/Reaparr/Reaparr/commit/b9ff3fae2ac95cd196c8c99c372c4684cded0cd3))
* **Web-UI:** Explain when completed files stay in the download folder ([9423748](https://github.com/Reaparr/Reaparr/commit/942374867c465f6e3f469da0633c03afd07e2a1f))
* **Web-UI:** Finish account discovery when no Plex servers are accessible ([56147de](https://github.com/Reaparr/Reaparr/commit/56147dec72f017d4d1eb637adb8a7cb744e81d96))
* **WebAPI:** Finish download pauses after a confirmed Quartz interruption ([7ac49ab](https://github.com/Reaparr/Reaparr/commit/7ac49ab836382fefe7aaf6772a8608e7ec7309d0))
* **Web-UI:** Finish failed manual connection checks without progress ([565815f](https://github.com/Reaparr/Reaparr/commit/565815f42ad2438e60f561e596524fc88f4142f2))
* **Web-UI:** Flush pending schedule limits before the editor unmounts ([0aeafb9](https://github.com/Reaparr/Reaparr/commit/0aeafb9a168585179eca377c993b5927e5c48fb2))
* **Web-UI:** Follow late connection details for selected background jobs ([7ea1967](https://github.com/Reaparr/Reaparr/commit/7ea1967e83b911783034a4d00b963b7d12cf6eb8))
* **WebAPI:** Gate remote logs on live telemetry consent and identity ([7236cd1](https://github.com/Reaparr/Reaparr/commit/7236cd162d2967e1e3509b0c68424c69cc335824))
* **WebAPI:** Group persistent download failures and hide alerts after recovery ([2615e84](https://github.com/Reaparr/Reaparr/commit/2615e84b28e07467cb87f87c1471eaccb4d4cda5))
* **WebAPI:** Guard default user creation against account conflicts ([b4a2d21](https://github.com/Reaparr/Reaparr/commit/b4a2d2196ea2b991f0ccbd67cf772ee1f683ffb9))
* **WebAPI:** Guard direct and DASH client resume and shutdown paths ([f5b9692](https://github.com/Reaparr/Reaparr/commit/f5b9692d22d3db53a16f949e6a5c25e0b41a1d1a))
* **WebAPI:** Guard direct download resumes against storage and artifact changes ([0007a5a](https://github.com/Reaparr/Reaparr/commit/0007a5a21a8046a9d6c5a51803027ad9e37020ac))
* **WebAPI:** Guard download admission, resume checkpoints and transfer handoffs ([dff77fe](https://github.com/Reaparr/Reaparr/commit/dff77fe4fd7d6b4b59a27b243afcf704c70c9642)), closes [#799](https://github.com/Reaparr/Reaparr/issues/799)
* **WebAPI:** Guard download selection, transfer ownership and lifecycle transitions ([48f1141](https://github.com/Reaparr/Reaparr/commit/48f1141c6c4137ccc8c04490f8cbcb0d5881c6ab))
* **WebAPI:** Guard library sync queue admission and cancellation ([5112ce8](https://github.com/Reaparr/Reaparr/commit/5112ce8023032c27f13e8348b2cc3d3e841e5e24))
* **WebAPI:** Guard movie comparisons against overlapping syncs and schedule replacement work ([19f42ee](https://github.com/Reaparr/Reaparr/commit/19f42eefc7fe258e815219455c9cb2d000b337cc))
* **WebAPI:** Guard Plex server access refresh and background job admission ([042595d](https://github.com/Reaparr/Reaparr/commit/042595dd9a252383ff1470a72ec489d759045c8b))
* **WebAPI:** Guard Plex sync, pause incompatible downloads and reduce probe noise ([8822566](https://github.com/Reaparr/Reaparr/commit/8822566d24fcb0cdd4456a2990cd267f7d5fc49a))
* **WebAPI:** Guard restart cleanup with the committed stop revision ([1d9e6a5](https://github.com/Reaparr/Reaparr/commit/1d9e6a59b092cd8914bdf249e9f0d0a6ff6944de))
* **WebAPI:** Guard TV and music comparisons against overlapping syncs and schedule replacement work ([9c9b522](https://github.com/Reaparr/Reaparr/commit/9c9b5223f351974294931d898a791e9edb8b66a1))
* **WebAPI:** Handle inaccessible directories and report capacity per volume ([c76c469](https://github.com/Reaparr/Reaparr/commit/c76c469f94f1cf8ab69a3c551ea781bd80f1888a))
* **WebAPI:** Handle recovered comparison jobs and concurrent scheduling races ([1d967ad](https://github.com/Reaparr/Reaparr/commit/1d967ad0088ef0a8e3ceac241b1569a13deb89e4))
* **WebAPI:** Handle Windows share capacity and preserve download storage failures ([9061e42](https://github.com/Reaparr/Reaparr/commit/9061e428cc7a0d956f3ac676c8fe1a7f0d2c0299))
* **WebAPI:** Harden header authentication and verify pipeline behavior ([59b1378](https://github.com/Reaparr/Reaparr/commit/59b1378c89c0a7e161ead23059cea2e2e08916f2))
* **WebAPI:** Harden Plex account updates and access refresh failures ([e3c9904](https://github.com/Reaparr/Reaparr/commit/e3c9904b4ca31da614f2e1b85b545c9c807869d5))
* **WebAPI:** Harden server deletion job lifecycle, vertical slices, and category enum ([32614c3](https://github.com/Reaparr/Reaparr/commit/32614c3a0d340028b5947e19b8d50e8766208738))
* **Web-UI:** Honor confirmation settings for every selected photo type ([9b7c27b](https://github.com/Reaparr/Reaparr/commit/9b7c27b6d0e06a13438ea3e30950732d553c60c1))
* **WebAPI:** Honor repeat cancellation of restored library syncs ([1a762bd](https://github.com/Reaparr/Reaparr/commit/1a762bd0e2a20cd9cf7a339087898cbc3dfa028e))
* **WebAPI:** Honor single-character terms in media overview searches ([c34b1e6](https://github.com/Reaparr/Reaparr/commit/c34b1e63ec787725afa25e15eaf40f7374cd5b65))
* **Web-UI:** Identify the scrolled poster by its full movie title ([6390fe5](https://github.com/Reaparr/Reaparr/commit/6390fe5f4dd936514bc88b186a40c9c32a9da55d))
* **WebAPI:** Ignore expired deadlines when waiting for job release ([189dc11](https://github.com/Reaparr/Reaparr/commit/189dc11436d4d6a4423db58b2ba670d41f0656e3))
* **WebAPI:** Ignore unmapped disk space fields in FolderPath test faker ([12d15c3](https://github.com/Reaparr/Reaparr/commit/12d15c39b091eb81a6685d4f1bf30fe8112080c0))
* **Web-UI:** Include isolated telemetry scripts in the shared browser build ([81184f7](https://github.com/Reaparr/Reaparr/commit/81184f77ffb23a2d70fc6eadbfff98bdf44ab034))
* **WebAPI:** Include maintained evaluation fixtures in CodeRabbit review ([9cbd3eb](https://github.com/Reaparr/Reaparr/commit/9cbd3eb2b9eec2971093e2190feb97a5a37f809e))
* **WebAPI:** Include uncached libraries in mixed media overviews ([88995ef](https://github.com/Reaparr/Reaparr/commit/88995ef51a652b3a10c8e82bb6cc34033440e395))
* **WebAPI:** Infer video quality from dimensions and filename when resolution is unusable ([213845e](https://github.com/Reaparr/Reaparr/commit/213845e9f28b5a5374659c8c1ea9e76b7f202435))
* **WebAPI:** Invalidate and schedule only affected library comparisons ([81cd2c5](https://github.com/Reaparr/Reaparr/commit/81cd2c5abc38736852b37831de6dd15e0b89f70d))
* **Web-UI:** Keep account dialog tabs equally sized on tablets ([f53c454](https://github.com/Reaparr/Reaparr/commit/f53c454dfe08e474fd0a629157eece2a815957a4))
* **frontend:** keep background Plex server inspections silent ([1c5d303](https://github.com/Reaparr/Reaparr/commit/1c5d303b3e2322a278d5e0ceea7f56acb08ddc92))
* **WebAPI:** Keep Direct writer completion and pending progress under one gate ([d9fc528](https://github.com/Reaparr/Reaparr/commit/d9fc528b8d6aa4b6299dc9f5786e96a0dcfa9d88))
* **WebAPI:** Keep filename match timeouts from aborting library sync ([c231f16](https://github.com/Reaparr/Reaparr/commit/c231f16a4c4978130535d655b18d8b218d28850d)), closes [#784](https://github.com/Reaparr/Reaparr/issues/784)
* **WebAPI:** Keep final transfer accounting separate from progress callbacks ([56a66e4](https://github.com/Reaparr/Reaparr/commit/56a66e4e63b6ba128a912f2f7e298ed1da93c726))
* **Web-UI:** Keep live speed samples intact during queue snapshot replay ([12b3ee0](https://github.com/Reaparr/Reaparr/commit/12b3ee09b841d0fada56a0c519b7e1a41a8651d4))
* **WebAPI:** Keep media details and TV comparison state scoped to matching items ([479550e](https://github.com/Reaparr/Reaparr/commit/479550e3a9153dc6591021396f477e7af7b275b7))
* **Web-UI:** Keep media dialog requests reactive and translate stream labels statically ([6935687](https://github.com/Reaparr/Reaparr/commit/6935687136603c2cd52fd6649fda6af9e2fb4a9b))
* **WebAPI:** Keep media queries and pagination scoped to accessible libraries ([6defa73](https://github.com/Reaparr/Reaparr/commit/6defa73a0e5eb38e739bc1ed41e0839ef18ec4d4))
* **WebAPI:** Keep Plex library counts lightweight across all media types ([5bd10ca](https://github.com/Reaparr/Reaparr/commit/5bd10ca89a2533b79383221e687099f8dbcc0dbb)), closes [#770](https://github.com/Reaparr/Reaparr/issues/770)
* **WebAPI:** Keep Quasar notification always on top ([db03d44](https://github.com/Reaparr/Reaparr/commit/db03d44cf5fa94121b61231045ddc0658b74c2ca))
* **WebAPI:** Keep restart metadata scoped to the selected download source ([e843b69](https://github.com/Reaparr/Reaparr/commit/e843b69bc52ee284353a2e3bc443860b0369cb13))
* **WebAPI:** Keep restarting download tasks in Restarting until dispatcher queues them ([9e5e7f3](https://github.com/Reaparr/Reaparr/commit/9e5e7f323484e1551352f157b882e336a4cf7be5))
* **Web-UI:** Keep Sonarr and Radarr deletion errors visible in the confirmation dialog ([2010ddf](https://github.com/Reaparr/Reaparr/commit/2010ddf4a2da8f2c16f0a9a3f1f761584543f2f5))
* **WebAPI:** Keep staged move progress out of published resume offsets ([aa20d80](https://github.com/Reaparr/Reaparr/commit/aa20d80cb20eaa46d1844d7b59e38f4f67c5d745))
* **WebAPI:** Keep the Direct progress lock private to each attempt ([2bcf798](https://github.com/Reaparr/Reaparr/commit/2bcf7987c6142a94b18e2e598beaca47673d4a2b))
* **Web-UI:** Keep the displayed photo aligned with refreshed catalog order ([b6a3ef1](https://github.com/Reaparr/Reaparr/commit/b6a3ef1f12b609019b57abd1169cf9135046672c))
* **WebAPI:** Keep Torznab search results consistent during catalog updates ([b7a4dcb](https://github.com/Reaparr/Reaparr/commit/b7a4dcb0d06c3daf9c42317c8e7ba892c851ca80))
* **WebAPI:** Leave access-denied moves for manual restart ([38289f3](https://github.com/Reaparr/Reaparr/commit/38289f3b3063aa61af0f4b7f123db24b978079ed))
* **WebAPI:** Limit cancellation retries to the observed sync admission ([3ef36af](https://github.com/Reaparr/Reaparr/commit/3ef36af70c5ee7fa22a94f226c91aa97b1017477))
* **WebAPI:** Limit retries on recurring Plex connection probes ([c98481b](https://github.com/Reaparr/Reaparr/commit/c98481bbdb3357d58d77b8ead33babeaf816e7d0))
* **Web-UI:** Load the refreshed photo before neighboring pages arrive ([982ee6f](https://github.com/Reaparr/Reaparr/commit/982ee6fe1d073fd85c77219fce3c7e886d093539))
* **WebAPI:** Log default app user setup failures at origin ([f8d48db](https://github.com/Reaparr/Reaparr/commit/f8d48db19db589ecf9e4daa880a631cd04e94da1))
* **WebAPI:** Log download storage failure origins ([f1ca06b](https://github.com/Reaparr/Reaparr/commit/f1ca06bc2fd14b07f72a0383470aa12e12bc7177))
* **WebAPI:** Log offline Plex library refreshes and gateway timeouts as warnings ([1c058d7](https://github.com/Reaparr/Reaparr/commit/1c058d707b8cfdcda933309ae7173f089b1ad713))
* **Web-UI:** Make media detail translations discoverable and remove retired labels ([3c4306f](https://github.com/Reaparr/Reaparr/commit/3c4306fd8d29a140ea425083e572835a2f9c9966))
* **WebAPI:** Map HTTP 429 rate-limit results in ResultDTOMapper ([2ded2b6](https://github.com/Reaparr/Reaparr/commit/2ded2b6123edb9214d0008f5cb031892fa768c65))
* **WebAPI:** Map TV episodes as Plex pages arrive ([c3f67aa](https://github.com/Reaparr/Reaparr/commit/c3f67aaf27b390dbb35256d6dacb4352c2d14834)), closes [#790](https://github.com/Reaparr/Reaparr/issues/790)
* **WebAPI:** Mask private operational fields in PostHog logs while preserving local diagnostics ([7b99fa2](https://github.com/Reaparr/Reaparr/commit/7b99fa207dd7d811cd74721ed49f152c6da9dfbd))
* **WebAPI:** Match background job snapshots to live Quartz payloads ([c990f99](https://github.com/Reaparr/Reaparr/commit/c990f990cf30bda32e48ea75e4606fa4bfba47d0))
* **WebAPI:** Match the restarted server by value in the queue event ([9e1f62a](https://github.com/Reaparr/Reaparr/commit/9e1f62af42c992993b536bbbef9d5f080a0870aa))
* **WebAPI:** Match Unicode media titles outside the structured filter parser ([a118da7](https://github.com/Reaparr/Reaparr/commit/a118da73fd18d17328204efe4c9c2f94c22d7a9a))
* **WebAPI:** Model a running scheduler in library sync completion tests ([9f2258d](https://github.com/Reaparr/Reaparr/commit/9f2258de564f9db1fe53a374474d14a25ec97f50))
* **WebAPI:** Normalize empty webhook headers and isolate notification failures ([43edb3e](https://github.com/Reaparr/Reaparr/commit/43edb3e9a07fe62d8f9262b8f43de0bf5f7a111e))
* **WebAPI:** Normalize Plex media filenames and cover mapping edge cases ([6ba9a50](https://github.com/Reaparr/Reaparr/commit/6ba9a50c28d5dacd1092aed730ec08ae078bd601))
* **WebAPI:** Notify once per distinct error message in a result ([eb23468](https://github.com/Reaparr/Reaparr/commit/eb23468b8bf7884d39874a3eb66d9ab5a48483c0))
* **WebAPI:** Notify only on actionable download failures without incident tracking ([5a610ef](https://github.com/Reaparr/Reaparr/commit/5a610ef46be0f694eeb5e7fe6ba2057fc802a343))
* **WebAPI:** Omit empty webhook headers on creation and delivery ([f24875d](https://github.com/Reaparr/Reaparr/commit/f24875d1881b5bc64fb6e30d3248a0a071b82d85))
* **WebAPI:** Omit sensitive server and network settings from telemetry profile ([1935735](https://github.com/Reaparr/Reaparr/commit/1935735aa70ac121be9a433f91adaab7f10f028f))
* **Web-UI:** Open library views from the photo album menu ([b920d10](https://github.com/Reaparr/Reaparr/commit/b920d103d284f368b28f85caaf0862042dbb81bd))
* **WebAPI:** Pass the snapshot context into page checks ([3b47fcd](https://github.com/Reaparr/Reaparr/commit/3b47fcd4680547653f67603fd73e93af65196ef6))
* **WebAPI:** Pause downloads on filesystem access denial until users resume them ([c1b4f63](https://github.com/Reaparr/Reaparr/commit/c1b4f631f9817a722323c421526d05e40a926cd0))
* **WebAPI:** Pause wrapped storage access denials without capturing permission exceptions ([299bcd9](https://github.com/Reaparr/Reaparr/commit/299bcd9fd3c6033581d2abb2ce6ee5e0c5db4321))
* **WebAPI:** Permit scoped optional diagnoses in PR evaluations ([af64f66](https://github.com/Reaparr/Reaparr/commit/af64f6665c9cb5114e3afa1c9332fda336329116))
* **Web-UI:** Position access history menus when virtual options render ([c204bc1](https://github.com/Reaparr/Reaparr/commit/c204bc1780468e447a98411de852fa13c2c9adc0))
* **Web-UI:** Position integration folder options after virtual rendering ([1b94d28](https://github.com/Reaparr/Reaparr/commit/1b94d2879ec0e9342f4368ee5e1d8b3224d757f1))
* **Web-UI:** Position log history when the startup overlay reveals the viewer ([7bc21a2](https://github.com/Reaparr/Reaparr/commit/7bc21a2c88adfd43b9939948dded64c22a4f3066))
* **WebAPI:** Preserve account identity and access during Plex refreshes ([953b233](https://github.com/Reaparr/Reaparr/commit/953b2330723c7759a15365a9b70f8a042ad14477))
* **WebAPI:** Preserve active download files during restart and deletion ([cb5edd6](https://github.com/Reaparr/Reaparr/commit/cb5edd6b5e50bdfabd439d83516eb8a8a2c40231))
* **WebAPI:** Preserve caller locations across nested and merged result exceptions ([b2501d9](https://github.com/Reaparr/Reaparr/commit/b2501d95dee40b2b0a92bca92f1a192e4286e7c6))
* **WebAPI:** Preserve complete diagnostic source extensions and lines ([a7820a6](https://github.com/Reaparr/Reaparr/commit/a7820a6037ee64ec53c472e993313133ddf687f9))
* **WebAPI:** Preserve completed files when removing repeat downloads ([2e8562c](https://github.com/Reaparr/Reaparr/commit/2e8562c697dc814695275029019d63edfab9f528))
* **WebAPI:** Preserve consented startup failure traces before identity loading ([c0a9523](https://github.com/Reaparr/Reaparr/commit/c0a95232cfb5484740585735a382ee222f70b95c))
* **WebAPI:** Preserve download history across media types ([564fc94](https://github.com/Reaparr/Reaparr/commit/564fc947f6e61d8565ba061d247060a909f99d67))
* **WebAPI:** Preserve download ownership across pause, restart and recovery ([685c6dd](https://github.com/Reaparr/Reaparr/commit/685c6dd854cf805486b6a1626b62fa2e7950976b))
* **WebAPI:** Preserve download state across pause, stop, restart and recovery ([0128a51](https://github.com/Reaparr/Reaparr/commit/0128a5134b607a533d09e036cab89d938f4aff0a))
* **WebAPI:** Preserve explicit request timeouts in API responses ([5542028](https://github.com/Reaparr/Reaparr/commit/55420288b3f5d76d9836b8c7cb19e0608463ad2b))
* **WebAPI:** Preserve independent concurrent folder edits ([96541af](https://github.com/Reaparr/Reaparr/commit/96541aff4537f43397faedab04c7ffb0f1ca8b71))
* **WebAPI:** Preserve library access and sync state across cancellation ([7f1b289](https://github.com/Reaparr/Reaparr/commit/7f1b289781854a3a5dc891bf58eb6465ad3deae0))
* **WebAPI:** Preserve move checkpoints and distinguish manual resumes from retries ([c1dd316](https://github.com/Reaparr/Reaparr/commit/c1dd316e8bd01c7073c20fe806ae03d13bf6219e))
* **WebAPI:** Preserve pending sync cancellations through startup recovery ([fff6543](https://github.com/Reaparr/Reaparr/commit/fff6543420d2d7e88497532c70840ec199d8ff2e))
* **WebAPI:** Preserve plain download files, saved folders and manual refresh holds ([8d6b818](https://github.com/Reaparr/Reaparr/commit/8d6b818f6c3c5a0869ddb22f5deadad5fc9affb5))
* **WebAPI:** Preserve queue deadlines and download client failures across job handoffs ([aed7327](https://github.com/Reaparr/Reaparr/commit/aed7327c991e0a14741b78ce33060afa4949bed5))
* **WebAPI:** Preserve repair metrics across pushes in the same session ([f24309c](https://github.com/Reaparr/Reaparr/commit/f24309c24eaf0eef34c92ee8f3179126ef5bb0d9))
* **WebAPI:** Preserve restored library syncs across cancelled checks ([632957c](https://github.com/Reaparr/Reaparr/commit/632957c52f051f8b3551aa6595fbac3d2f7885d3))
* **WebAPI:** Preserve result details when logging failures ([9ec94ab](https://github.com/Reaparr/Reaparr/commit/9ec94abab73061215107760615b538d933ec106e))
* **WebAPI:** Preserve retry cooldowns until downloads make progress ([b00392b](https://github.com/Reaparr/Reaparr/commit/b00392b6c63428c0a24f058c888827fc0b44cede))
* **WebAPI:** Preserve sanitized call sites from text-only exception stacks ([2405d2f](https://github.com/Reaparr/Reaparr/commit/2405d2f96731ebab873cece9dc43d227490ae179))
* **WebAPI:** Preserve server connections on partial Plex discovery and filter tokenless entries ([9544ebd](https://github.com/Reaparr/Reaparr/commit/9544ebd3ead6121ad3462cde06c611a884cdaf13))
* **WebAPI:** Preserve usable server credentials from either Plex resource view ([fb0e91c](https://github.com/Reaparr/Reaparr/commit/fb0e91ce15e0c90e2ae8bac2f8e49c2917062c2f))
* **WebAPI:** Propagate library comparison cancellations as logged results ([17fe03b](https://github.com/Reaparr/Reaparr/commit/17fe03b3ee1bdfead03b686cf528fe2c15354de4))
* **WebAPI:** Propagate non-duplicate scheduler errors from ExecuteJobs ([a7d0ad6](https://github.com/Reaparr/Reaparr/commit/a7d0ad660f7b4d8b6b2f636800f845d4cf713483))
* **WebAPI:** Protect download files during deletion and disabled-library stops ([f1254cc](https://github.com/Reaparr/Reaparr/commit/f1254cc3f860ea7c9579a8a4ebda7cb4c976eb71))
* **WebAPI:** Protect download output paths and resumable file transfers ([634fc83](https://github.com/Reaparr/Reaparr/commit/634fc83786012754981a3b21423677ace721295f))
* **WebAPI:** Protect download state and task identity across persistence boundaries ([dea0c70](https://github.com/Reaparr/Reaparr/commit/dea0c70c23fce26aa7a6d984e2ce26578daeccf6))
* **WebAPI:** Protect folder assignments and restore library defaults safely ([4f128ea](https://github.com/Reaparr/Reaparr/commit/4f128ea708cfbdf1bd9b117936c9d71ec2cebd13))
* **WebAPI:** Protect native PostHog exception details while preserving diagnostic stacks ([be4e65f](https://github.com/Reaparr/Reaparr/commit/be4e65faf5b12eec539341c193ace2a5ce2a1a35))
* **WebAPI:** Protect resumable moves and unrelated destination files ([9d285fd](https://github.com/Reaparr/Reaparr/commit/9d285fd041d35aed21ed35d1d2da49f2e6eb8a6a))
* **WebAPI:** Protect settings during configuration loading and legacy migration ([b3d30e6](https://github.com/Reaparr/Reaparr/commit/b3d30e6c0d8f2078dab6f7edc5ae878e8dafd730))
* **WebAPI:** Protect shared Plex access during account and server changes ([7d3d8ea](https://github.com/Reaparr/Reaparr/commit/7d3d8ea458a13b1ac0434db11e573027b9ea01cb))
* **WebAPI:** Protect staging files across the download-to-move handoff ([d4db824](https://github.com/Reaparr/Reaparr/commit/d4db824ba1b52c9f4ee3e6217be828a3074b38c3))
* **WebAPI:** Publish download deletions even when parent loading fails ([588006b](https://github.com/Reaparr/Reaparr/commit/588006b52f0f05a6491e6a21c0f3144707a05592))
* **WebAPI:** Publish new media files only after the transfer completes ([352dc09](https://github.com/Reaparr/Reaparr/commit/352dc099dcf0f375d8bcca4b69e2b617d1278a97))
* **WebAPI:** Queue Other Videos with custom destinations without a saved folder ID ([aacb4c4](https://github.com/Reaparr/Reaparr/commit/aacb4c4fec0b56c8c659c95e9dbce26b2fa51006)), closes [#788](https://github.com/Reaparr/Reaparr/issues/788)
* **WebAPI:** Recheck the download queue when a failed job is still registered ([03d17fc](https://github.com/Reaparr/Reaparr/commit/03d17fcec01730d393dbd057c424e242213b665b))
* **Web-UI:** Reconcile resolved notifications by ID across live updates and reconnects ([6f84042](https://github.com/Reaparr/Reaparr/commit/6f840424c344f567de0c8d82458d8dc5331fe014))
* **WebAPI:** Reconcile scheduled downloads and pending progress updates ([661fbed](https://github.com/Reaparr/Reaparr/commit/661fbedd343fa79e8fe9dac35712c3661b49d84d))
* **WebAPI:** Recover abandoned SQLite migration locks on startup ([cec10f5](https://github.com/Reaparr/Reaparr/commit/cec10f57f43eb0e483abcdd1f3b31db269e814af))
* **WebAPI:** Recover from SQLite corruption during migration lock cleanup ([8a09482](https://github.com/Reaparr/Reaparr/commit/8a09482deda7a5616c3b03de179493fa9d0bb6db))
* **Web-UI:** Recover from stale startup module loads on splash overlay ([915188d](https://github.com/Reaparr/Reaparr/commit/915188d806846aef3f7c1e7d6cb439b68cbc767e))
* **WebAPI:** Recover interrupted Plex server deletions on startup ([f30cc89](https://github.com/Reaparr/Reaparr/commit/f30cc8975567af7e384c564c7d0ea551e883addc))
* **WebAPI:** Reduce Plex page sizes faster within the existing timeout budget ([dd1d6e2](https://github.com/Reaparr/Reaparr/commit/dd1d6e2522e663fac0d6b1915c4dda87c97e8b0f))
* **WebAPI:** Refresh configured folders before clean downloads ([b50e80d](https://github.com/Reaparr/Reaparr/commit/b50e80d7ad077e10ec6692f625eca05a4e97feff))
* **WebAPI:** Reject empty images and verify photo browsing boundaries ([07550e9](https://github.com/Reaparr/Reaparr/commit/07550e9b9445dea4bcc41dc536e579227b59343f))
* **WebAPI:** Reject empty quoted and block skill descriptions ([a4a8252](https://github.com/Reaparr/Reaparr/commit/a4a82529623caf381b43be05eea60ea306f7f128))
* **WebAPI:** Reject incomplete Plex inventories before reconciliation ([2467615](https://github.com/Reaparr/Reaparr/commit/2467615e0ea86d135944ae8aca44acf475a20ac3))
* **WebAPI:** Reject inconsistent Plex page totals and unprogressed pages during sync ([706c33a](https://github.com/Reaparr/Reaparr/commit/706c33a547e0ee5533837da791570e4753837ea2))
* **WebAPI:** Reject mismatched download selections and deduplicate media parts ([939a626](https://github.com/Reaparr/Reaparr/commit/939a626845ab1218e571a0dded14b6e348cdcc44))
* **WebAPI:** Reject stale library sync firings before processing ([ca28718](https://github.com/Reaparr/Reaparr/commit/ca2871860aee243cb6d326ccd4d7ac7f6970b6b2))
* **WebAPI:** Release shared photo partials when all owners are selected ([cf8b265](https://github.com/Reaparr/Reaparr/commit/cf8b2657a44946c43397b9d134d8610aef9e737e))
* **Web-UI:** Remove counts from media detail metadata headings ([0a82070](https://github.com/Reaparr/Reaparr/commit/0a8207063ed96f85b1f1c6b77744366f2f7f5788))
* **WebAPI:** Remove owned partials when a download has already stopped ([e5dd547](https://github.com/Reaparr/Reaparr/commit/e5dd5477aaebeb0fb5ba9a437c54c4a07e2dac4e))
* **WebAPI:** Remove redundant download type and namespace qualifiers ([8104cab](https://github.com/Reaparr/Reaparr/commit/8104cab37fa06302babb84fb213f1d6320da232b))
* **WebAPI:** Remove redundant logger qualifications in tests ([84187b7](https://github.com/Reaparr/Reaparr/commit/84187b71aaa3c9c46e5d7bbaa0cb3fb301446ff4))
* **Web-UI:** Replay only requested media navigation on view changes ([0569c98](https://github.com/Reaparr/Reaparr/commit/0569c9833e198408f2e83341914b7ca59f53ebed))
* **Web-UI:** Report failed server pauses as well as resumes ([ca0dd6c](https://github.com/Reaparr/Reaparr/commit/ca0dd6c077298efe2ded709fd723bc69ed77e52b))
* **Web-UI:** Report Plex server discovery failures for the newly created account ([086d755](https://github.com/Reaparr/Reaparr/commit/086d7551b531d2c0f44543aededa707db788d4bb))
* **WebAPI:** Report retained download filenames to Radarr and Sonarr ([aff597e](https://github.com/Reaparr/Reaparr/commit/aff597e572b7f195b851547c7da1434a734cac99))
* **Web-UI:** Report unconfirmed download log deletion ([04fc279](https://github.com/Reaparr/Reaparr/commit/04fc27995ba0549cb4eef9234ae7ded2831a34ad))
* **WebAPI:** Require executable workflow steps for evaluation commands ([97321b6](https://github.com/Reaparr/Reaparr/commit/97321b6e5bca886610f325f7b37771a449253f50))
* **Web-UI:** Require library and server access on the same account ([d1639f5](https://github.com/Reaparr/Reaparr/commit/d1639f51976149ec7055f488ef93771b114c4bf5))
* **WebAPI:** Reserve download output paths until direct and DASH writers close ([6cd2451](https://github.com/Reaparr/Reaparr/commit/6cd2451dba33290ca25be04819db77c406f40df9))
* **WebAPI:** Reserve time for the next Plex attempt before honoring Retry-After ([44a40af](https://github.com/Reaparr/Reaparr/commit/44a40af6955828fbc570d0d0855be78c36d92a19))
* **WebAPI:** Reset paused photo progress when staging is deleted ([37ef1d0](https://github.com/Reaparr/Reaparr/commit/37ef1d01b5706a0a4848def99c1fd14cf528161c))
* **WebAPI:** Resolve AppHost unit test compile error and InspectCode warnings ([02b8b71](https://github.com/Reaparr/Reaparr/commit/02b8b719ac38031d5a38b4cbd36de350c406e6fc))
* **WebAPI:** Resolve corrected download folders when resuming invalid paths ([5df02e3](https://github.com/Reaparr/Reaparr/commit/5df02e3c414b8fa77835a122a8a1bbe66982db74))
* **WebAPI:** Resolve declared package binaries from Bun lock metadata ([62ed84a](https://github.com/Reaparr/Reaparr/commit/62ed84a68b96eece371bf28509930a92db29be19))
* **Web-UI:** Resolve ESLint errors in telemetry tests ([53aa000](https://github.com/Reaparr/Reaparr/commit/53aa000eccf305c3aa7ab4cb94ac68828721b6c6))
* **WebAPI:** Resolve selected Plex versions and parts before streaming ([253285a](https://github.com/Reaparr/Reaparr/commit/253285aebe387c38d26bf0e9789ff39a4bde6832))
* **WebAPI:** Respect bounded Retry-After delays for Plex requests ([99f63e8](https://github.com/Reaparr/Reaparr/commit/99f63e8f54f27f8e1d06f7479810082fdc591fd0))
* **WebAPI:** Respect disabled Plex accounts and verify access refresh outcomes ([aa0b68b](https://github.com/Reaparr/Reaparr/commit/aa0b68b455b9a1204c80e98f7365fb4e8768243c))
* **Web-UI:** Respect server name privacy in download failure notifications ([0b4697f](https://github.com/Reaparr/Reaparr/commit/0b4697fd6f89531b9ac6aa7ebe2a6b6e3849e5bf))
* **WebAPI:** Restart paused overwrites when no bytes were copied ([217a1cc](https://github.com/Reaparr/Reaparr/commit/217a1cc9a520dc315ec6f39dab45d8d5e3485611))
* **WebAPI:** Restart stale partial downloads after checking storage availability ([ab8c86a](https://github.com/Reaparr/Reaparr/commit/ab8c86aa92f60c6023421232a7abdb0a666961d7))
* **WebAPI:** Restore provisional download queue entries after scheduling failures ([ca58aab](https://github.com/Reaparr/Reaparr/commit/ca58aabc682dbbbcdeb9c6608f2d9f41c7328184))
* **Web-UI:** Restore Resume for paused servers on the Downloads page ([1357b4b](https://github.com/Reaparr/Reaparr/commit/1357b4be7f97c75c70f9bf672b1b0ec0076514b1))
* **Web-UI:** Restrict automatic PostHog properties to safe browser and interaction details ([6c7a180](https://github.com/Reaparr/Reaparr/commit/6c7a18006e28edc53c3401e5f5d3dc4543a05ef1))
* **WebAPI:** Restrict download deletion and completed task cleanup ([c04ee83](https://github.com/Reaparr/Reaparr/commit/c04ee8324034b283fee2bad239d6f51cf757eb72))
* **WebAPI:** Restrict sensitive properties in telemetry events and download activities ([36800f8](https://github.com/Reaparr/Reaparr/commit/36800f8c3ffb3fc57fa4ec036aca78de45b28e0c))
* **WebAPI:** Resume interrupted file moves from verified destination bytes ([f0ad88c](https://github.com/Reaparr/Reaparr/commit/f0ad88c36587984039f63d7c27b1ff27396d9df3)), closes [#680](https://github.com/Reaparr/Reaparr/issues/680)
* **WebAPI:** Retain incomplete sync cancellations after account replacement ([234a51d](https://github.com/Reaparr/Reaparr/commit/234a51d283fedc0a1a30fc461ea8cfd09b628e99))
* **Web-UI:** Retain only the latest 10000 live log entries ([2f2c15b](https://github.com/Reaparr/Reaparr/commit/2f2c15b2945a8d054af957da8312808d9be04750))
* **WebAPI:** Retain repair timing across successful job reruns ([24b9fe3](https://github.com/Reaparr/Reaparr/commit/24b9fe3d2bc310dadeace373c01534d8b10c58fe))
* **WebAPI:** Retain shared builds for the 30-day rerun window ([ad0a06c](https://github.com/Reaparr/Reaparr/commit/ad0a06cd8993637880f03ac0403df1642fd0dd9e))
* **WebAPI:** Retry failed overwrites without mistaking the original for copied bytes ([a823ee8](https://github.com/Reaparr/Reaparr/commit/a823ee810ca7d405e0bf4da12418b5166c4ec3e1))
* **WebAPI:** Retry failed scheduled pauses before the next opening ([6f03968](https://github.com/Reaparr/Reaparr/commit/6f03968a4be3aa8f171cdc6aec81a349692859bc))
* **WebAPI:** Retry timed queue checks after failed server lookups ([ad3af79](https://github.com/Reaparr/Reaparr/commit/ad3af791cbc0ac0cc1ab710f84e730259308e996))
* **WebAPI:** Return 504 for upstream request timeouts ([502d1ff](https://github.com/Reaparr/Reaparr/commit/502d1ffd231ad9cf97e0bf1daf9941a79514a441))
* **Web-UI:** Sanitize PostHog exceptions while retaining source map identifiers ([601a044](https://github.com/Reaparr/Reaparr/commit/601a044427bb9a976cd9d11e61b73a07cc4a24aa))
* **WebAPI:** Scope download callback state and release move deferrals once ([88adc1b](https://github.com/Reaparr/Reaparr/commit/88adc1b47a25305330333ad7b8f984ed5b9dc362))
* **WebAPI:** Scope download cleanup and deletion to selected tasks ([7911072](https://github.com/Reaparr/Reaparr/commit/7911072fb844fca7ec7392ca9c6a78caabb41370))
* **WebAPI:** Scope download history to the requested task hierarchy ([e26bd61](https://github.com/Reaparr/Reaparr/commit/e26bd61703c9603c42e37955d93c8635ca24e96c))
* **WebAPI:** Scope library refreshes and sync queue cancellation ([e3d01a7](https://github.com/Reaparr/Reaparr/commit/e3d01a71be4655665322349831cef8ed9281ff6e))
* **WebAPI:** Scope media queries and metadata filters to the selected library ([f95880f](https://github.com/Reaparr/Reaparr/commit/f95880f4f3303857044466ac2661cb90f0c316c3))
* **Web-UI:** Scope OTP placeholder styles to AccountVerificationCodeDialog ([e553ae5](https://github.com/Reaparr/Reaparr/commit/e553ae5d83eade3eb26570a7f711971a16ef0bdb))
* **WebAPI:** Scope retained failure timestamps to the active session file ([db422a8](https://github.com/Reaparr/Reaparr/commit/db422a8bc3aaceebf51cdd067b5567726c89a634))
* **WebAPI:** Scope server access and library discovery to eligible records ([d578eaf](https://github.com/Reaparr/Reaparr/commit/d578eafd71fae3d1ec9b734c8130526269bbff1d))
* **Web-UI:** Scroll to the latest log after the virtual list mounts ([0a4566d](https://github.com/Reaparr/Reaparr/commit/0a4566dbb7a73adf199d4c3d91d60bef8c247ae6))
* **WebAPI:** Seed immutable Plex identifiers in the plain-file restart fixture ([a90471c](https://github.com/Reaparr/Reaparr/commit/a90471ce401210566d5f3eeb9f9157e0ab826fa8))
* **WebAPI:** Send large Discord changelogs as Markdown attachments ([abfc9a7](https://github.com/Reaparr/Reaparr/commit/abfc9a7b3e5a63da0ee4ea640b6cae757e4843f5)), closes [#769](https://github.com/Reaparr/Reaparr/issues/769)
* **Web-UI:** Separate download confirmation types from setup declarations ([9e533a2](https://github.com/Reaparr/Reaparr/commit/9e533a249a03898ac827f1c05023cedd88b75648))
* **Web-UI:** Separate schedule types and remove unused start translations ([9dfbfa2](https://github.com/Reaparr/Reaparr/commit/9dfbfa2291f610d5d4a9a6e97176cfbb0345cbd2))
* **WebAPI:** Serialize download admission and wake partially admitted batches ([85b590d](https://github.com/Reaparr/Reaparr/commit/85b590daa46d309c954560dc9d28129efa1cfa89))
* **WebAPI:** Serialize stale resume resets with buffered download progress ([be62b53](https://github.com/Reaparr/Reaparr/commit/be62b5366b8c2c9a1ab06185d831bf06a1e0b764))
* **Web-UI:** Show release years on movie and TV posters ([a880c50](https://github.com/Reaparr/Reaparr/commit/a880c5090198d5f8f78d5baf0e2abb084f0a632e))
* **Web-UI:** Skip server discovery for newly disabled accounts ([ca58a0b](https://github.com/Reaparr/Reaparr/commit/ca58a0b62293d63a05e82956c3e53c03dbb62f14))
* **WebAPI:** Skip stale music libraries at comparison scheduling and dispatch ([88a4114](https://github.com/Reaparr/Reaparr/commit/88a4114d8d725fd375c3bde7cc82fb4edc11edd3))
* **WebAPI:** Skip the rolling dev-latest tag before release version parsing ([eef8611](https://github.com/Reaparr/Reaparr/commit/eef8611880d825a3f239ee3d6a88505f6f893f82))
* **WebAPI:** Stop creating anonymous Docker volumes for media paths ([a99c492](https://github.com/Reaparr/Reaparr/commit/a99c49250b062447c784b617df25d4b543acaa39))
* **WebAPI:** Stop library sync admission during Quartz shutdown ([d572753](https://github.com/Reaparr/Reaparr/commit/d572753445cc0dd1d7546d203cf9b7f1f42dccc3))
* **WebAPI:** Stop retrying direct transfers when Plex returns not found ([be9172b](https://github.com/Reaparr/Reaparr/commit/be9172be14abb98cce8dba28c91ba9f9403f63f3))
* **WebAPI:** Stream the selected Other Videos original by media and part ID ([e8ef9bb](https://github.com/Reaparr/Reaparr/commit/e8ef9bb68f4c7a3c5157e1c6c1c961311050053f))
* **WebAPI:** Strengthen library synchronization and media overview coverage ([0d9cf3b](https://github.com/Reaparr/Reaparr/commit/0d9cf3b0aa9faa6bd49b2bf07bdd73af13ef0591))
* **WebAPI:** Strip private HTTP details from traces while preserving route and failure diagnostics ([7cd5dd1](https://github.com/Reaparr/Reaparr/commit/7cd5dd10d3b81f04ee9d37aca5e52fb4a4b06ec6))
* **Web-UI:** Surface failed reconciliation after server download commands ([c8fa7be](https://github.com/Reaparr/Reaparr/commit/c8fa7bed113b3469003d37e3c38a9147eaa50d90))
* **WebAPI:** Sync each Plex library with an authorized account ([f9bbbb4](https://github.com/Reaparr/Reaparr/commit/f9bbbb4820857fc43b56d13823086370e70e72b6))
* **WebAPI:** Sync Plex libraries across all eligible accounts ([18f2eb4](https://github.com/Reaparr/Reaparr/commit/18f2eb45be6ab218606167798e71828be157ed99)), closes [#789](https://github.com/Reaparr/Reaparr/issues/789)
* **WebAPI:** Tolerate player entries and tokenless servers in Plex discovery ([b35f198](https://github.com/Reaparr/Reaparr/commit/b35f1980b1a24c67e3f7d0d8c29b79503e354f65))
* **Web-UI:** Track server restore refresh subscription in serverStore ([d880389](https://github.com/Reaparr/Reaparr/commit/d880389ae853651ad1bae0463653356f4509ec6a))
* **WebAPI:** Use a ready Direct media URL fallback after transient probe failures ([31e2a9c](https://github.com/Reaparr/Reaparr/commit/31e2a9c75d59c4a0196b84ec95e24cb809132597))
* **WebAPI:** Use canonical host platform labels without enum reflection ([f8261bb](https://github.com/Reaparr/Reaparr/commit/f8261bb4183f97c9185178d6ff21fb3f2141d242))
* **Web-UI:** Use date-fns for library access timeline dates ([a42e34e](https://github.com/Reaparr/Reaparr/commit/a42e34eb304e30fd1bb7c622a894f68d440eb28d))
* **Web-UI:** Use deletion category enum and unique row selectors in background activity ([5df5b0c](https://github.com/Reaparr/Reaparr/commit/5df5b0c03549198bb2b20b6f0aa98e285493e540))
* **Web-UI:** Use lint-safe server cleanup and deletion request handling ([775bd17](https://github.com/Reaparr/Reaparr/commit/775bd1701b774c32e09d1701c564dcca2a543699))
* **WebAPI:** Use post-stop progress when preserving plain download files ([f8b4ed9](https://github.com/Reaparr/Reaparr/commit/f8b4ed95ba6cc45497c6f771faab1f502d25f142))
* **WebAPI:** Use Result.Try in Quartz batch scheduling and direct resume lookup ([6bc18d1](https://github.com/Reaparr/Reaparr/commit/6bc18d14f8152af9b02f4b2c27dfb4d2b1e2d0bf))
* **WebAPI:** Use the caller name for the test job activity ([dda0892](https://github.com/Reaparr/Reaparr/commit/dda089223362dd7ce9e722ae6efa39764bacb6ce))
* **WebAPI:** Use the Quartz running state for queue continuation ([a8319ae](https://github.com/Reaparr/Reaparr/commit/a8319aea1224bf85fb402d246168100b039034e3))
* **Web-UI:** Use the registered account alias for the server owner ([a1e2874](https://github.com/Reaparr/Reaparr/commit/a1e2874fc06826ed9931241311138e7db67043f1))
* **WebAPI:** Validate download roots before appending media directories ([d8a1e5e](https://github.com/Reaparr/Reaparr/commit/d8a1e5e0d2549d3018134fa614b377a3040bd30e))
* **WebAPI:** Validate folder paths and protect referenced destinations ([8a4c61c](https://github.com/Reaparr/Reaparr/commit/8a4c61c800ceee25a4f720d5a6791c0a2be36f46))
* **WebAPI:** Validate Plex connection hosts and isolate server status checks ([ee5b852](https://github.com/Reaparr/Reaparr/commit/ee5b8520bcc4be128fd847c0c3d59702cbab768e))
* **WebAPI:** Validate Radarr and Sonarr destination assignments ([cf15cb2](https://github.com/Reaparr/Reaparr/commit/cf15cb2292dbb1505538d6daea6febcc9f444015))
* **WebAPI:** Validate the monitor state directory before atomic replacement ([6f26332](https://github.com/Reaparr/Reaparr/commit/6f2633297120554f25d5077a264ea065c19ebdb8))
* **WebAPI:** Validate Torznab category filters and feed selection ([469af1b](https://github.com/Reaparr/Reaparr/commit/469af1bd66e95ff747746fdd18e1d823fff4bf17))
* **WebAPI:** Verify Plex server identities and keep shared URLs per server ([dbbf0dc](https://github.com/Reaparr/Reaparr/commit/dbbf0dc21baf5b474e816e3fec1a29fd179d1e1e)), closes [#793](https://github.com/Reaparr/Reaparr/issues/793)
* **WebAPI:** Verify the scheduler status probe on late sync completion ([34789b7](https://github.com/Reaparr/Reaparr/commit/34789b70fcfd725446c02d47c5294925aa7a3844))
* **Web-UI:** Wait for the exact filtered log list after search ([d242d26](https://github.com/Reaparr/Reaparr/commit/d242d26638a588f900b660b9ef0432b9b237dc52))
* **WebAPI:** Warn when Quartz cannot acquire scheduled triggers ([b32632b](https://github.com/Reaparr/Reaparr/commit/b32632b364cc1b8982448acc469bb9cf76ec9520)), closes [#757](https://github.com/Reaparr/Reaparr/issues/757)
* **Web-UI:** Warn when Sonarr or Radarr deletion is unconfirmed ([57a1321](https://github.com/Reaparr/Reaparr/commit/57a1321637407c28fa18e52a4901fe1793cfe99f))


### Features

* **WebAPI:** Add GetPlexServerLocationCommandHandler to estimate server location based on public address ([22ae705](https://github.com/Reaparr/Reaparr/commit/22ae705bc2ce26530da94b3699d0ca2b34283fab))
* **Web-UI:** Add interactive schedule chips to download server headers ([f7cdd4e](https://github.com/Reaparr/Reaparr/commit/f7cdd4e6fb02baf9067911e93f9eee11b7e46894))
* **Web-UI:** Add per-server download schedules and pause controls ([8c6de17](https://github.com/Reaparr/Reaparr/commit/8c6de171c29b0140e405f1de136369caaf1be12c)), closes [#779](https://github.com/Reaparr/Reaparr/issues/779)
* **WebAPI:** Add telemetry reporting preference and update related DTOs and settings ([bfe038b](https://github.com/Reaparr/Reaparr/commit/bfe038bb25240aae8058345360c203bb42b17472))
* **Web-UI:** Add usage and error reporting preference to Advanced settings ([03e891e](https://github.com/Reaparr/Reaparr/commit/03e891eaa0c750a58b7067b9aed848ccd5af900b))
* **WebAPI:** Allow individual server to have separate download schedules ([63f1f9b](https://github.com/Reaparr/Reaparr/commit/63f1f9b15f4fae8ba5bcbcc7dcda748cb5db7efa))
* **WebAPI:** Enforce server-wide pauses and local download windows ([ede31ea](https://github.com/Reaparr/Reaparr/commit/ede31ea8e658649e171022f6ed2a43edf9260ecd)), closes [#779](https://github.com/Reaparr/Reaparr/issues/779)
* **WebAPI:** Enrich media details and inspect Plex files and streams in batches ([8db46f4](https://github.com/Reaparr/Reaparr/commit/8db46f47ecde76d282dd3f32f07ab7af3611389c))
* **WebAPI:** Export the internal OpenAPI document without starting Reaparr ([a96d03b](https://github.com/Reaparr/Reaparr/commit/a96d03b32bd4e03e42a376ecea6560721d02a018))
* **Web-UI:** Gate browser telemetry initialization and live toggle on settings ([9162a7e](https://github.com/Reaparr/Reaparr/commit/9162a7ec20b76dfbf309383b3abf7d957723d00b))
* **Telemetry:** Implement disable toggle for telemetry ([c96f91b](https://github.com/Reaparr/Reaparr/commit/c96f91be52fd78c37385faeb1b38505e2e6064c2))
* **WebAPI:** Implement GetPlexServerLocation and GetPlexServerCapabilities endpoints with corresponding commands and DTOs ([58817ec](https://github.com/Reaparr/Reaparr/commit/58817ec4b88e93895db86b1d9fecd58b78843113))
* **WebAPI:** Introduce end-to-end testing framework with Playwright integration ([adf65b0](https://github.com/Reaparr/Reaparr/commit/adf65b0434df184900384beedd3c1b81d95ccb2c))
* **WebAPI:** Measure download transfers, Plex connectivity and media query performance ([d73e64a](https://github.com/Reaparr/Reaparr/commit/d73e64a76e961f356b5c8b547007bf5b9c74a09b))
* **WebAPI:** Monitor PR attempts and review changes with private session metrics ([c98fde2](https://github.com/Reaparr/Reaparr/commit/c98fde254920a52dad1e3bf207162de56eba824d))
* **WebAPI:** Persist one open download incident per server and failure type ([735e8ba](https://github.com/Reaparr/Reaparr/commit/735e8ba3d02b8dcb18a5b24f4ca5f3d59a385943))
* **Web-UI:** Redesign media details and add live file and stream inspection ([45fc63f](https://github.com/Reaparr/Reaparr/commit/45fc63fd3b00d1dc6d4925e86792a70cbd8de890))
* **WebAPI:** Report host platform and detection source in telemetry ([12dcaab](https://github.com/Reaparr/Reaparr/commit/12dcaab24bd7f962255e969ff7534b2bacf58e69))
* **WebAPI:** Report sustained CI budget overruns against comparable runs ([a7090b1](https://github.com/Reaparr/Reaparr/commit/a7090b168b1ac8f7102111494d8f2a43c900099d))
* **Web-UI:** Show downloaded size and queue ETA per server ([2ce5747](https://github.com/Reaparr/Reaparr/commit/2ce574734cb40386b4d3fb22815add55a7a2becd)), closes [#774](https://github.com/Reaparr/Reaparr/issues/774)
* **Web-UI:** Show Plex server location, capabilities and account access in the server dialog ([f0139aa](https://github.com/Reaparr/Reaparr/commit/f0139aad7dd3b0c3d29f4e6fc3a2a3e048f10f73))
* **WebAPI:** Track download origins, schedule enforcement, setup and notification outcomes ([89ab1d2](https://github.com/Reaparr/Reaparr/commit/89ab1d2a77ad9a70cd359d542e3ec489507bcb5b))
* **Web-UI:** Track feature discovery, eligibility and download intent ([cd9126d](https://github.com/Reaparr/Reaparr/commit/cd9126da179199191cb92242a43b85bdd4e4d782))
* **Web-UI:** Track server deletions and display the stored Plex pass ([58cbc74](https://github.com/Reaparr/Reaparr/commit/58cbc7491195a64d5763e1f7dfdadeaea2e15e4c))
* **Web-UI:** Track startup, queue recovery, Plex compatibility and installation size ([1309a4a](https://github.com/Reaparr/Reaparr/commit/1309a4a78cb35dc8024fbb6cc258f253bd90c5d2))
* **Web-UI:** Unify weekly download schedules and remove manual server speed limits ([0718095](https://github.com/Reaparr/Reaparr/commit/071809591942ef0172743af4f2bd20572fa77d8d))


### Performance Improvements

* **WebAPI:** Avoid SQLite writes for existing library metadata ([d706ce3](https://github.com/Reaparr/Reaparr/commit/d706ce387e298f5ace28a4c71201dd10515bdfcc))
* **WebAPI:** Balance CI workloads and unify PR repair workflows ([e27e535](https://github.com/Reaparr/Reaparr/commit/e27e53511c9098f03edc1ab561adc532e56b5866))
* **WebAPI:** Balance inspections and integration fixtures and parallelize coverage processing ([103c498](https://github.com/Reaparr/Reaparr/commit/103c498c55bb4268985ae5872a9f8c9f48fea3c8))
* **WebAPI:** Balance integration shards and collect CI history alongside coverage ([2dafe72](https://github.com/Reaparr/Reaparr/commit/2dafe725341794a50843dfb5c9bbbb5cf89a2ec1))
* **Web-UI:** Balance slow Vitest files and package only Linux x64 browser runtimes ([44c4f9f](https://github.com/Reaparr/Reaparr/commit/44c4f9f12339eb601d9083e3e6aaebcdb366f33c))
* **WebAPI:** Build TV parent lookups without duplicate inventory lists ([ab23cb1](https://github.com/Reaparr/Reaparr/commit/ab23cb19b97f2186cef0558506fa590bb1150d16))
* **WebAPI:** Clone migrated SQLite schemas into fresh isolated fixtures ([7ac5179](https://github.com/Reaparr/Reaparr/commit/7ac517939243a6b4014fa4a0c9cff7b86df9e057))
* **WebAPI:** Match TV and music libraries before taking the SQLite write lock ([d058059](https://github.com/Reaparr/Reaparr/commit/d058059d4bd51438e6648070129a386e5cd1c172))
* **WebAPI:** Parallelize browser preparation and share integration builds with measured CI evidence ([83cf35c](https://github.com/Reaparr/Reaparr/commit/83cf35caea2b16a4148d701a2c56bce1e8d7c24b))
* **WebAPI:** Populate shared NuGet caches from solution restores ([ece35c8](https://github.com/Reaparr/Reaparr/commit/ece35c85241ae2bc4ad79cf797876dd2b9a5a590))
* **WebAPI:** Reduce SQLite cascade work during Plex server deletion ([1158c70](https://github.com/Reaparr/Reaparr/commit/1158c705351ae722668eac730172e9dec19bac2d)), closes [#773](https://github.com/Reaparr/Reaparr/issues/773)
* **WebAPI:** Release raw episode metadata as TV sync maps it ([f52eb3c](https://github.com/Reaparr/Reaparr/commit/f52eb3c5219d3ded7206e9efab6d66540413f998))
* **WebAPI:** Release raw Plex DTOs incrementally across library sync mappers ([ce1ca97](https://github.com/Reaparr/Reaparr/commit/ce1ca97ec9ee53e5d64efbfa102749f78357da3c))
* **Application:** Reset TV libraries without loading the old hierarchy ([08d6d70](https://github.com/Reaparr/Reaparr/commit/08d6d70d4856f3f17125ca8bf5424b67cb631f89))
* **WebAPI:** Share browser preparation and verify sharded CI results ([311933c](https://github.com/Reaparr/Reaparr/commit/311933c9c4c8cbff5480b4e1ced09aa6377dfb78))
* **WebAPI:** Share two builds across smaller unit suites ([7987c74](https://github.com/Reaparr/Reaparr/commit/7987c74bc4a9bb6bb5ae7273763e2b67412a032a))
* **Web-UI:** Virtualize the log viewer and load history only when opened ([0d04d95](https://github.com/Reaparr/Reaparr/commit/0d04d951861407c6b1052aef70c102a8fba8d111))

# [1.1.0-dev.3](https://github.com/Reaparr/Reaparr/compare/v1.1.0-dev.2...v1.1.0-dev.3) (2027-01-01)


### Bug Fixes

* **WebAPI:** Accept confirmed Plex page boundaries after duplicate rows and diagnose empty pages ([634bf62](https://github.com/Reaparr/Reaparr/commit/634bf62f93f3afa235ddc5817824f612f66a4b4e))
* **WebAPI:** Accept indentless YAML step lists without crossing sibling keys ([42da6bb](https://github.com/Reaparr/Reaparr/commit/42da6bbe828603711d1492db640b4e3fc0b7d3d0))
* **WebAPI:** Avoid capturing disposable download attempts in callbacks ([897ca14](https://github.com/Reaparr/Reaparr/commit/897ca14084d9ef42b099f7bc97596b922b103a1d))
* **WebAPI:** Bind fork runs without PR membership to the head repository ([267834c](https://github.com/Reaparr/Reaparr/commit/267834c88c380ebdf60770efb56d246d33d6af92))
* **Web-UI:** Cancel pending log requests when LiveLogViewer unmounts ([13bb244](https://github.com/Reaparr/Reaparr/commit/13bb244b3616236e5567ced48bf0a506e931e7f1))
* **WebAPI:** Compare normalized download and destination roots ([45d2cff](https://github.com/Reaparr/Reaparr/commit/45d2cff567796892030d8f3cad4315e381e8f802))
* **Web-UI:** Confirm successful server inspection requests ([db208d5](https://github.com/Reaparr/Reaparr/commit/db208d53690e948e6c096fc4bbe0b94340a53a97))
* **Web-UI:** Correct log filter indentation ([43b517a](https://github.com/Reaparr/Reaparr/commit/43b517aeb0933fcb4290b77ed2461beb1f6634a7))
* **WebAPI:** Count verified Direct download bytes when progress arrives late ([471e3c8](https://github.com/Reaparr/Reaparr/commit/471e3c814ddc51af0f76c820bcec07d07d58aedd))
* **WebAPI:** Decode quoted skill names before checking references ([0b4ba8d](https://github.com/Reaparr/Reaparr/commit/0b4ba8dea3ea129b3d2cc1458e0a552c40709330))
* **WebAPI:** Detect empty integration schemas after SQLite opens the file ([ea30cc5](https://github.com/Reaparr/Reaparr/commit/ea30cc5ac9acafaa3df2a39ee9acbbcbb5128f4e))
* **WebAPI:** Disambiguate download origin telemetry keys ([d686591](https://github.com/Reaparr/Reaparr/commit/d686591cf7efd1b1fb95cbb07f9066aaae6d7b80))
* **WebAPI:** Distinguish retained jobs from missing CI reports ([dd54e12](https://github.com/Reaparr/Reaparr/commit/dd54e1294480954bee9bd0627560844786010d8d))
* **WebAPI:** Emit the last PR snapshot when GitHub reads fail ([1508c49](https://github.com/Reaparr/Reaparr/commit/1508c49bc4926c44bc84678c5dec6ab827c3fc64))
* **WebAPI:** Evaluate historical fixture costs against current verified shards ([8d35549](https://github.com/Reaparr/Reaparr/commit/8d3554995b3f96de12071616b0852d202df0b67e))
* **WebAPI:** Exclude retained jobs from rerun timing ([5113e10](https://github.com/Reaparr/Reaparr/commit/5113e10b41e1035de91d2db7700537885a10ba88))
* **Web-UI:** Expect only eager startup requests during recovery ([4a635d3](https://github.com/Reaparr/Reaparr/commit/4a635d3fd01c7b98920c91abdab1aa74cf8dc084))
* **WebAPI:** Guard Plex sync, pause incompatible downloads and reduce probe noise ([8822566](https://github.com/Reaparr/Reaparr/commit/8822566d24fcb0cdd4456a2990cd267f7d5fc49a))
* **WebAPI:** Guard restart cleanup with the committed stop revision ([1d9e6a5](https://github.com/Reaparr/Reaparr/commit/1d9e6a59b092cd8914bdf249e9f0d0a6ff6944de))
* **Web-UI:** Identify the scrolled poster by its full movie title ([6390fe5](https://github.com/Reaparr/Reaparr/commit/6390fe5f4dd936514bc88b186a40c9c32a9da55d))
* **Web-UI:** Include isolated telemetry scripts in the shared browser build ([81184f7](https://github.com/Reaparr/Reaparr/commit/81184f77ffb23a2d70fc6eadbfff98bdf44ab034))
* **WebAPI:** Include maintained evaluation fixtures in CodeRabbit review ([9cbd3eb](https://github.com/Reaparr/Reaparr/commit/9cbd3eb2b9eec2971093e2190feb97a5a37f809e))
* **WebAPI:** Include uncached libraries in mixed media overviews ([88995ef](https://github.com/Reaparr/Reaparr/commit/88995ef51a652b3a10c8e82bb6cc34033440e395))
* **WebAPI:** Keep final transfer accounting separate from progress callbacks ([56a66e4](https://github.com/Reaparr/Reaparr/commit/56a66e4e63b6ba128a912f2f7e298ed1da93c726))
* **WebAPI:** Log offline Plex library refreshes and gateway timeouts as warnings ([1c058d7](https://github.com/Reaparr/Reaparr/commit/1c058d707b8cfdcda933309ae7173f089b1ad713))
* **WebAPI:** Match the restarted server by value in the queue event ([9e1f62a](https://github.com/Reaparr/Reaparr/commit/9e1f62af42c992993b536bbbef9d5f080a0870aa))
* **WebAPI:** Model a running scheduler in library sync completion tests ([9f2258d](https://github.com/Reaparr/Reaparr/commit/9f2258de564f9db1fe53a374474d14a25ec97f50))
* **WebAPI:** Pass the snapshot context into page checks ([3b47fcd](https://github.com/Reaparr/Reaparr/commit/3b47fcd4680547653f67603fd73e93af65196ef6))
* **WebAPI:** Permit scoped optional diagnoses in PR evaluations ([af64f66](https://github.com/Reaparr/Reaparr/commit/af64f6665c9cb5114e3afa1c9332fda336329116))
* **Web-UI:** Position access history menus when virtual options render ([c204bc1](https://github.com/Reaparr/Reaparr/commit/c204bc1780468e447a98411de852fa13c2c9adc0))
* **Web-UI:** Position integration folder options after virtual rendering ([1b94d28](https://github.com/Reaparr/Reaparr/commit/1b94d2879ec0e9342f4368ee5e1d8b3224d757f1))
* **Web-UI:** Position log history when the startup overlay reveals the viewer ([7bc21a2](https://github.com/Reaparr/Reaparr/commit/7bc21a2c88adfd43b9939948dded64c22a4f3066))
* **WebAPI:** Preserve complete diagnostic source extensions and lines ([a7820a6](https://github.com/Reaparr/Reaparr/commit/a7820a6037ee64ec53c472e993313133ddf687f9))
* **WebAPI:** Preserve plain download files, saved folders and manual refresh holds ([8d6b818](https://github.com/Reaparr/Reaparr/commit/8d6b818f6c3c5a0869ddb22f5deadad5fc9affb5))
* **WebAPI:** Preserve repair metrics across pushes in the same session ([f24309c](https://github.com/Reaparr/Reaparr/commit/f24309c24eaf0eef34c92ee8f3179126ef5bb0d9))
* **WebAPI:** Reduce Plex page sizes faster within the existing timeout budget ([dd1d6e2](https://github.com/Reaparr/Reaparr/commit/dd1d6e2522e663fac0d6b1915c4dda87c97e8b0f))
* **WebAPI:** Refresh configured folders before clean downloads ([b50e80d](https://github.com/Reaparr/Reaparr/commit/b50e80d7ad077e10ec6692f625eca05a4e97feff))
* **WebAPI:** Reject empty quoted and block skill descriptions ([a4a8252](https://github.com/Reaparr/Reaparr/commit/a4a82529623caf381b43be05eea60ea306f7f128))
* **Web-UI:** Remove counts from media detail metadata headings ([0a82070](https://github.com/Reaparr/Reaparr/commit/0a8207063ed96f85b1f1c6b77744366f2f7f5788))
* **WebAPI:** Remove redundant download type and namespace qualifiers ([8104cab](https://github.com/Reaparr/Reaparr/commit/8104cab37fa06302babb84fb213f1d6320da232b))
* **WebAPI:** Remove redundant logger qualifications in tests ([84187b7](https://github.com/Reaparr/Reaparr/commit/84187b71aaa3c9c46e5d7bbaa0cb3fb301446ff4))
* **Web-UI:** Replay only requested media navigation on view changes ([0569c98](https://github.com/Reaparr/Reaparr/commit/0569c9833e198408f2e83341914b7ca59f53ebed))
* **WebAPI:** Require executable workflow steps for evaluation commands ([97321b6](https://github.com/Reaparr/Reaparr/commit/97321b6e5bca886610f325f7b37771a449253f50))
* **WebAPI:** Resolve declared package binaries from Bun lock metadata ([62ed84a](https://github.com/Reaparr/Reaparr/commit/62ed84a68b96eece371bf28509930a92db29be19))
* **Web-UI:** Retain only the latest 10000 live log entries ([2f2c15b](https://github.com/Reaparr/Reaparr/commit/2f2c15b2945a8d054af957da8312808d9be04750))
* **WebAPI:** Retain repair timing across successful job reruns ([24b9fe3](https://github.com/Reaparr/Reaparr/commit/24b9fe3d2bc310dadeace373c01534d8b10c58fe))
* **WebAPI:** Retain shared builds for the 30-day rerun window ([ad0a06c](https://github.com/Reaparr/Reaparr/commit/ad0a06cd8993637880f03ac0403df1642fd0dd9e))
* **WebAPI:** Scope retained failure timestamps to the active session file ([db422a8](https://github.com/Reaparr/Reaparr/commit/db422a8bc3aaceebf51cdd067b5567726c89a634))
* **Web-UI:** Scroll to the latest log after the virtual list mounts ([0a4566d](https://github.com/Reaparr/Reaparr/commit/0a4566dbb7a73adf199d4c3d91d60bef8c247ae6))
* **WebAPI:** Seed immutable Plex identifiers in the plain-file restart fixture ([a90471c](https://github.com/Reaparr/Reaparr/commit/a90471ce401210566d5f3eeb9f9157e0ab826fa8))
* **Web-UI:** Separate download confirmation types from setup declarations ([9e533a2](https://github.com/Reaparr/Reaparr/commit/9e533a249a03898ac827f1c05023cedd88b75648))
* **Web-UI:** Show release years on movie and TV posters ([a880c50](https://github.com/Reaparr/Reaparr/commit/a880c5090198d5f8f78d5baf0e2abb084f0a632e))
* **WebAPI:** Skip the rolling dev-latest tag before release version parsing ([eef8611](https://github.com/Reaparr/Reaparr/commit/eef8611880d825a3f239ee3d6a88505f6f893f82))
* **WebAPI:** Stop library sync admission during Quartz shutdown ([d572753](https://github.com/Reaparr/Reaparr/commit/d572753445cc0dd1d7546d203cf9b7f1f42dccc3))
* **WebAPI:** Use a ready Direct media URL fallback after transient probe failures ([31e2a9c](https://github.com/Reaparr/Reaparr/commit/31e2a9c75d59c4a0196b84ec95e24cb809132597))
* **WebAPI:** Use canonical host platform labels without enum reflection ([f8261bb](https://github.com/Reaparr/Reaparr/commit/f8261bb4183f97c9185178d6ff21fb3f2141d242))
* **WebAPI:** Use the caller name for the test job activity ([dda0892](https://github.com/Reaparr/Reaparr/commit/dda089223362dd7ce9e722ae6efa39764bacb6ce))
* **WebAPI:** Use the Quartz running state for queue continuation ([a8319ae](https://github.com/Reaparr/Reaparr/commit/a8319aea1224bf85fb402d246168100b039034e3))
* **WebAPI:** Validate the monitor state directory before atomic replacement ([6f26332](https://github.com/Reaparr/Reaparr/commit/6f2633297120554f25d5077a264ea065c19ebdb8))
* **WebAPI:** Verify the scheduler status probe on late sync completion ([34789b7](https://github.com/Reaparr/Reaparr/commit/34789b70fcfd725446c02d47c5294925aa7a3844))
* **Web-UI:** Wait for the exact filtered log list after search ([d242d26](https://github.com/Reaparr/Reaparr/commit/d242d26638a588f900b660b9ef0432b9b237dc52))


### Features

* **WebAPI:** Measure download transfers, Plex connectivity and media query performance ([d73e64a](https://github.com/Reaparr/Reaparr/commit/d73e64a76e961f356b5c8b547007bf5b9c74a09b))
* **WebAPI:** Monitor PR attempts and review changes with private session metrics ([c98fde2](https://github.com/Reaparr/Reaparr/commit/c98fde254920a52dad1e3bf207162de56eba824d))
* **WebAPI:** Report host platform and detection source in telemetry ([12dcaab](https://github.com/Reaparr/Reaparr/commit/12dcaab24bd7f962255e969ff7534b2bacf58e69))
* **WebAPI:** Report sustained CI budget overruns against comparable runs ([a7090b1](https://github.com/Reaparr/Reaparr/commit/a7090b168b1ac8f7102111494d8f2a43c900099d))
* **WebAPI:** Track download origins, schedule enforcement, setup and notification outcomes ([89ab1d2](https://github.com/Reaparr/Reaparr/commit/89ab1d2a77ad9a70cd359d542e3ec489507bcb5b))
* **Web-UI:** Track feature discovery, eligibility and download intent ([cd9126d](https://github.com/Reaparr/Reaparr/commit/cd9126da179199191cb92242a43b85bdd4e4d782))
* **Web-UI:** Track startup, queue recovery, Plex compatibility and installation size ([1309a4a](https://github.com/Reaparr/Reaparr/commit/1309a4a78cb35dc8024fbb6cc258f253bd90c5d2))


### Performance Improvements

* **WebAPI:** Balance CI workloads and unify PR repair workflows ([e27e535](https://github.com/Reaparr/Reaparr/commit/e27e53511c9098f03edc1ab561adc532e56b5866))
* **WebAPI:** Balance inspections and integration fixtures and parallelize coverage processing ([103c498](https://github.com/Reaparr/Reaparr/commit/103c498c55bb4268985ae5872a9f8c9f48fea3c8))
* **WebAPI:** Balance integration shards and collect CI history alongside coverage ([2dafe72](https://github.com/Reaparr/Reaparr/commit/2dafe725341794a50843dfb5c9bbbb5cf89a2ec1))
* **Web-UI:** Balance slow Vitest files and package only Linux x64 browser runtimes ([44c4f9f](https://github.com/Reaparr/Reaparr/commit/44c4f9f12339eb601d9083e3e6aaebcdb366f33c))
* **WebAPI:** Clone migrated SQLite schemas into fresh isolated fixtures ([7ac5179](https://github.com/Reaparr/Reaparr/commit/7ac517939243a6b4014fa4a0c9cff7b86df9e057))
* **WebAPI:** Parallelize browser preparation and share integration builds with measured CI evidence ([83cf35c](https://github.com/Reaparr/Reaparr/commit/83cf35caea2b16a4148d701a2c56bce1e8d7c24b))
* **WebAPI:** Populate shared NuGet caches from solution restores ([ece35c8](https://github.com/Reaparr/Reaparr/commit/ece35c85241ae2bc4ad79cf797876dd2b9a5a590))
* **WebAPI:** Share browser preparation and verify sharded CI results ([311933c](https://github.com/Reaparr/Reaparr/commit/311933c9c4c8cbff5480b4e1ced09aa6377dfb78))
* **WebAPI:** Share two builds across smaller unit suites ([7987c74](https://github.com/Reaparr/Reaparr/commit/7987c74bc4a9bb6bb5ae7273763e2b67412a032a))
* **Web-UI:** Virtualize the log viewer and load history only when opened ([0d04d95](https://github.com/Reaparr/Reaparr/commit/0d04d951861407c6b1052aef70c102a8fba8d111))

# [1.1.0-dev.2](https://github.com/Reaparr/Reaparr/compare/v1.1.0-dev.1...v1.1.0-dev.2) (2026-12-31)


### Bug Fixes

* **WebAPI:** Align media enrichment and stream mapping with nullable inputs ([5b36a99](https://github.com/Reaparr/Reaparr/commit/5b36a996aea8013d941eab7c77864cba887e2d40))
* **WebAPI:** Defer move alerts until automatic retries stop ([db0f27b](https://github.com/Reaparr/Reaparr/commit/db0f27bc63e59248f53b2aab401d7050eb37b115))
* **WebAPI:** Distinguish download retries from actionable failures and successful recovery ([6889246](https://github.com/Reaparr/Reaparr/commit/6889246837f3d0bb7a7aea2bd77c662ae095f61d))
* **WebAPI:** Group persistent download failures and hide alerts after recovery ([2615e84](https://github.com/Reaparr/Reaparr/commit/2615e84b28e07467cb87f87c1471eaccb4d4cda5))
* **WebAPI:** Guard download admission, resume checkpoints and transfer handoffs ([dff77fe](https://github.com/Reaparr/Reaparr/commit/dff77fe4fd7d6b4b59a27b243afcf704c70c9642)), closes [#799](https://github.com/Reaparr/Reaparr/issues/799)
* **Web-UI:** Keep account dialog tabs equally sized on tablets ([f53c454](https://github.com/Reaparr/Reaparr/commit/f53c454dfe08e474fd0a629157eece2a815957a4))
* **WebAPI:** Keep Direct writer completion and pending progress under one gate ([d9fc528](https://github.com/Reaparr/Reaparr/commit/d9fc528b8d6aa4b6299dc9f5786e96a0dcfa9d88))
* **Web-UI:** Keep media dialog requests reactive and translate stream labels statically ([6935687](https://github.com/Reaparr/Reaparr/commit/6935687136603c2cd52fd6649fda6af9e2fb4a9b))
* **WebAPI:** Keep the Direct progress lock private to each attempt ([2bcf798](https://github.com/Reaparr/Reaparr/commit/2bcf7987c6142a94b18e2e598beaca47673d4a2b))
* **Web-UI:** Make media detail translations discoverable and remove retired labels ([3c4306f](https://github.com/Reaparr/Reaparr/commit/3c4306fd8d29a140ea425083e572835a2f9c9966))
* **WebAPI:** Notify once per distinct error message in a result ([eb23468](https://github.com/Reaparr/Reaparr/commit/eb23468b8bf7884d39874a3eb66d9ab5a48483c0))
* **WebAPI:** Notify only on actionable download failures without incident tracking ([5a610ef](https://github.com/Reaparr/Reaparr/commit/5a610ef46be0f694eeb5e7fe6ba2057fc802a343))
* **Web-UI:** Reconcile resolved notifications by ID across live updates and reconnects ([6f84042](https://github.com/Reaparr/Reaparr/commit/6f840424c344f567de0c8d82458d8dc5331fe014))
* **WebAPI:** Recover abandoned SQLite migration locks on startup ([cec10f5](https://github.com/Reaparr/Reaparr/commit/cec10f57f43eb0e483abcdd1f3b31db269e814af))
* **WebAPI:** Recover from SQLite corruption during migration lock cleanup ([8a09482](https://github.com/Reaparr/Reaparr/commit/8a09482deda7a5616c3b03de179493fa9d0bb6db))
* **WebAPI:** Scope download callback state and release move deferrals once ([88adc1b](https://github.com/Reaparr/Reaparr/commit/88adc1b47a25305330333ad7b8f984ed5b9dc362))
* **WebAPI:** Stop creating anonymous Docker volumes for media paths ([a99c492](https://github.com/Reaparr/Reaparr/commit/a99c49250b062447c784b617df25d4b543acaa39))
* **Web-UI:** Use date-fns for library access timeline dates ([a42e34e](https://github.com/Reaparr/Reaparr/commit/a42e34eb304e30fd1bb7c622a894f68d440eb28d))


### Features

* **Web-UI:** Add interactive schedule chips to download server headers ([f7cdd4e](https://github.com/Reaparr/Reaparr/commit/f7cdd4e6fb02baf9067911e93f9eee11b7e46894))
* **WebAPI:** Enrich media details and inspect Plex files and streams in batches ([8db46f4](https://github.com/Reaparr/Reaparr/commit/8db46f47ecde76d282dd3f32f07ab7af3611389c))
* **WebAPI:** Export the internal OpenAPI document without starting Reaparr ([a96d03b](https://github.com/Reaparr/Reaparr/commit/a96d03b32bd4e03e42a376ecea6560721d02a018))
* **WebAPI:** Introduce end-to-end testing framework with Playwright integration ([adf65b0](https://github.com/Reaparr/Reaparr/commit/adf65b0434df184900384beedd3c1b81d95ccb2c))
* **WebAPI:** Persist one open download incident per server and failure type ([735e8ba](https://github.com/Reaparr/Reaparr/commit/735e8ba3d02b8dcb18a5b24f4ca5f3d59a385943))
* **Web-UI:** Redesign media details and add live file and stream inspection ([45fc63f](https://github.com/Reaparr/Reaparr/commit/45fc63fd3b00d1dc6d4925e86792a70cbd8de890))

# [1.1.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v1.0.0...v1.1.0-dev.1) (2026-12-28)


### Bug Fixes

* **WebAPI:** Accept a single Plex profile review language ([b583011](https://github.com/Reaparr/Reaparr/commit/b58301175b65af40f27bafcc9b7013a9c5433b44)), closes [#785](https://github.com/Reaparr/Reaparr/issues/785)
* **WebAPI:** Accept numeric Plex TV credits marker preferences ([0ef8a57](https://github.com/Reaparr/Reaparr/commit/0ef8a578b99659109c96197c0d83833984e578ba))
* **WebAPI:** Accept quoted numeric fields in Plex transcode decision payloads ([43881e3](https://github.com/Reaparr/Reaparr/commit/43881e3afcc6b014bf983b54ddbe20e827b96092))
* **WebAPI:** Accept tri-state credits marker preferences across Plex metadata models ([0aacf18](https://github.com/Reaparr/Reaparr/commit/0aacf18230af90ad522722864bc24b2940927e50))
* **WebAPI:** Align download previews and task generation with media selections ([7f4eafa](https://github.com/Reaparr/Reaparr/commit/7f4eafa1ec0411ae72a2cda08f71037143e32fcd))
* **WebAPI:** Align Plex validation responses with gateway timeout mapping ([f24b047](https://github.com/Reaparr/Reaparr/commit/f24b0479245ea1fdf2696baab958be75ceea6078))
* **Web-UI:** Align the Analytics toggle with other settings and add localized help ([7ac0fae](https://github.com/Reaparr/Reaparr/commit/7ac0fae996652167a54f07d1f0f6de4eb254b0a8))
* **WebAPI:** Apply episode selectors consistently across Torznab searches ([c47f017](https://github.com/Reaparr/Reaparr/commit/c47f0173b5a5dc3e8fa3ff17718c932f968d5295))
* **WebAPI:** Avoid modified closure warning in music library comparison ([9ac97d8](https://github.com/Reaparr/Reaparr/commit/9ac97d80a15cedc0c7ca1f0059802332cd9eebe2))
* **WebAPI:** Back off stalled download retries until progress or manual requeue ([71f2eab](https://github.com/Reaparr/Reaparr/commit/71f2eab7e7d553c01c148a2180e3b83559010280))
* **WebAPI:** Batch comparison lookups below SQLite parameter limits ([054ef79](https://github.com/Reaparr/Reaparr/commit/054ef79acddcc9b4d041a22f587b5e52e8e64150))
* **WebAPI:** Batch owned comparison and filtered navigation lookups below SQLite limits ([b2d7f28](https://github.com/Reaparr/Reaparr/commit/b2d7f28243d65551dbca2befb1a464745ce038ab))
* **WebAPI:** Batch remaining media metadata and TV comparison ID queries ([9096b02](https://github.com/Reaparr/Reaparr/commit/9096b026d4090eb4e198dcdb44b92523cd2b0896))
* **WebAPI:** Bind Quartz cancellation to the scheduled sync admission ([c0f641a](https://github.com/Reaparr/Reaparr/commit/c0f641a2f504694677d04aba577045c3324dbbaa))
* **WebAPI:** Block scheduler startup when interrupted downloads cannot recover ([f200d7c](https://github.com/Reaparr/Reaparr/commit/f200d7cb930b1798baf739af08683fc66dcffdd3))
* **WebAPI:** Bound diagnostic stack matching and name the method capture ([a57f0d8](https://github.com/Reaparr/Reaparr/commit/a57f0d8fa7069b3eec2a8920a2d21e72889fc40b))
* **WebAPI:** Bound Unix desktop relaunch paths and bind the listener once ([b18efc0](https://github.com/Reaparr/Reaparr/commit/b18efc0705b49f7c59874d590558485a6b880fcc)), closes [#786](https://github.com/Reaparr/Reaparr/issues/786)
* **WebAPI:** Cancel superseded TV comparisons without reporting job failures ([5905eab](https://github.com/Reaparr/Reaparr/commit/5905eab36373dd3ee11f8de750ec7c76db29bb72))
* **WebAPI:** Capture Result.Try caller locations in exceptions ([629e93b](https://github.com/Reaparr/Reaparr/commit/629e93bc64a2cf8d395c4a1b3b2057d6f7712a37))
* **WebAPI:** Check staging space and cover direct download output conflicts ([34323b0](https://github.com/Reaparr/Reaparr/commit/34323b032fa3f322517372f2d0827b90011d7f41))
* **WebAPI:** Classify DASH 404 responses as source unavailable ([dbb0051](https://github.com/Reaparr/Reaparr/commit/dbb005183dd0e45aa3114ba25f70a482f3bf2910))
* **WebAPI:** Classify interrupted Plex connections as server unreachable ([9c5bdb8](https://github.com/Reaparr/Reaparr/commit/9c5bdb858701dfa2557de81bbb35ecd68f67faf6)), closes [#792](https://github.com/Reaparr/Reaparr/issues/792)
* **WebAPI:** Clean shared staging files for jointly deleted paused moves ([a4a1064](https://github.com/Reaparr/Reaparr/commit/a4a10649539408bbcb04420c658c2687d79649aa))
* **WebAPI:** Clear a queued full refresh when the user cancels it ([1c86e50](https://github.com/Reaparr/Reaparr/commit/1c86e50fea01c086ff73634b0127e1a631a42bdf))
* **Web-UI:** Clear genre filters when switching between music and video ([42b92a0](https://github.com/Reaparr/Reaparr/commit/42b92a0bcac745967f1e4700e2e6cbdb1c0fc762))
* **Web-UI:** Coalesce server schedule transition refreshes and reconcile concurrent updates ([f0afe29](https://github.com/Reaparr/Reaparr/commit/f0afe2978c9c065b4bddbe5dede3b9a1055df60a))
* **WebAPI:** Commit movie and episode tasks with their queue logs ([354043e](https://github.com/Reaparr/Reaparr/commit/354043e8a8686fd48040a6cf676ca4f44600ad78))
* **WebAPI:** Compare only the first schedule row for each server ([e505592](https://github.com/Reaparr/Reaparr/commit/e505592d121088df43cb7cf08705e1e74394de81))
* **WebAPI:** Complete comparison cleanup before pending sync reads ([e9e6fb1](https://github.com/Reaparr/Reaparr/commit/e9e6fb128aa32ad27073abc9f49449099c24f1ec))
* **WebAPI:** Decline invalid CORS origins without throwing ([f711400](https://github.com/Reaparr/Reaparr/commit/f711400dcd6ae020e77ea172d0b2f7b4f8e472ff)), closes [#787](https://github.com/Reaparr/Reaparr/issues/787)
* **WebAPI:** Detect HTTP/2 and secondary GitHub rate limits in Velopack updates ([524fd03](https://github.com/Reaparr/Reaparr/commit/524fd03be15e508a511dc2d3a56dae7702759695))
* **WebAPI:** Distinguish download probe timeouts from caller cancellations ([3da0452](https://github.com/Reaparr/Reaparr/commit/3da045261797e4c7406cf2d5d8add17eed4c6258))
* **WebAPI:** Distinguish GitHub rate limits from desktop update failures ([6f9530d](https://github.com/Reaparr/Reaparr/commit/6f9530dfd69d6ef9ef1d321a22edc950c1f37316))
* **Web-UI:** Distinguish masked server clocks from confirmed timezone fallback ([22457f4](https://github.com/Reaparr/Reaparr/commit/22457f4dabf6ae11f150210847cc26778de6b405))
* **Web-UI:** Distinguish unsynced and failed libraries from empty libraries ([6dbcd6c](https://github.com/Reaparr/Reaparr/commit/6dbcd6c1d8e1054ce56908e12b3db5f6846e5d60))
* **WebAPI:** Download Plex files with an account authorized for their library ([a8d27e9](https://github.com/Reaparr/Reaparr/commit/a8d27e97caf50b809ef11ca10707f343e1c38b25))
* **WebAPI:** Enforce media query boundaries across library types ([4a0a796](https://github.com/Reaparr/Reaparr/commit/4a0a796fec98037c6704224f83e0f79d93e918ff))
* **WebAPI:** Enforce Plex connection validation and check outcomes ([fd9cc40](https://github.com/Reaparr/Reaparr/commit/fd9cc40505de7225c2828950d677d75214fb13a4))
* **WebAPI:** Enforce remaining budget across retries after a Plex Retry-After wait ([73abc04](https://github.com/Reaparr/Reaparr/commit/73abc0438e4a780e3f01d38a0ded16f955f2e5a5))
* **WebAPI:** Enforce server ownership and connection scope ([4733abe](https://github.com/Reaparr/Reaparr/commit/4733abe3088e5fc1fd498476be7239df2463c77c))
* **WebAPI:** Enhance logging for download progress with contextual information ([399bd18](https://github.com/Reaparr/Reaparr/commit/399bd189b4ca87280c485e1e9973544726c0e144))
* **WebUI:** Enhance parameter redaction to include search and path parameters ([804adfa](https://github.com/Reaparr/Reaparr/commit/804adfa25fad3b997d340d1cebbe583f29f52b4c))
* **WebAPI:** Enhance SPA static file handling with cache control for HTML and Nuxt assets ([f12b68d](https://github.com/Reaparr/Reaparr/commit/f12b68d960ccaf05cd8cedd5690a966cf7571cef))
* **WebAPI:** Exclude owned servers from automated searches and grabs ([b5abb5e](https://github.com/Reaparr/Reaparr/commit/b5abb5ecde15f38da05bbb63c9f0789406f71ab3))
* **Web-UI:** Exclude search text, filter values and bulk task IDs from usage events ([026b6d3](https://github.com/Reaparr/Reaparr/commit/026b6d3d1b02ece26ea226cd5f88a17b5a5d5abd))
* **Web-UI:** Explain unconfirmed download actions and paused server starts ([b9ff3fa](https://github.com/Reaparr/Reaparr/commit/b9ff3fae2ac95cd196c8c99c372c4684cded0cd3))
* **Web-UI:** Explain when completed files stay in the download folder ([9423748](https://github.com/Reaparr/Reaparr/commit/942374867c465f6e3f469da0633c03afd07e2a1f))
* **Web-UI:** Finish account discovery when no Plex servers are accessible ([56147de](https://github.com/Reaparr/Reaparr/commit/56147dec72f017d4d1eb637adb8a7cb744e81d96))
* **WebAPI:** Finish download pauses after a confirmed Quartz interruption ([7ac49ab](https://github.com/Reaparr/Reaparr/commit/7ac49ab836382fefe7aaf6772a8608e7ec7309d0))
* **Web-UI:** Finish failed manual connection checks without progress ([565815f](https://github.com/Reaparr/Reaparr/commit/565815f42ad2438e60f561e596524fc88f4142f2))
* **Web-UI:** Flush pending schedule limits before the editor unmounts ([0aeafb9](https://github.com/Reaparr/Reaparr/commit/0aeafb9a168585179eca377c993b5927e5c48fb2))
* **Web-UI:** Follow late connection details for selected background jobs ([7ea1967](https://github.com/Reaparr/Reaparr/commit/7ea1967e83b911783034a4d00b963b7d12cf6eb8))
* **WebAPI:** Gate remote logs on live telemetry consent and identity ([7236cd1](https://github.com/Reaparr/Reaparr/commit/7236cd162d2967e1e3509b0c68424c69cc335824))
* **WebAPI:** Guard default user creation against account conflicts ([b4a2d21](https://github.com/Reaparr/Reaparr/commit/b4a2d2196ea2b991f0ccbd67cf772ee1f683ffb9))
* **WebAPI:** Guard direct and DASH client resume and shutdown paths ([f5b9692](https://github.com/Reaparr/Reaparr/commit/f5b9692d22d3db53a16f949e6a5c25e0b41a1d1a))
* **WebAPI:** Guard direct download resumes against storage and artifact changes ([0007a5a](https://github.com/Reaparr/Reaparr/commit/0007a5a21a8046a9d6c5a51803027ad9e37020ac))
* **WebAPI:** Guard download selection, transfer ownership and lifecycle transitions ([48f1141](https://github.com/Reaparr/Reaparr/commit/48f1141c6c4137ccc8c04490f8cbcb0d5881c6ab))
* **WebAPI:** Guard library sync queue admission and cancellation ([5112ce8](https://github.com/Reaparr/Reaparr/commit/5112ce8023032c27f13e8348b2cc3d3e841e5e24))
* **WebAPI:** Guard movie comparisons against overlapping syncs and schedule replacement work ([19f42ee](https://github.com/Reaparr/Reaparr/commit/19f42eefc7fe258e815219455c9cb2d000b337cc))
* **WebAPI:** Guard Plex server access refresh and background job admission ([042595d](https://github.com/Reaparr/Reaparr/commit/042595dd9a252383ff1470a72ec489d759045c8b))
* **WebAPI:** Guard TV and music comparisons against overlapping syncs and schedule replacement work ([9c9b522](https://github.com/Reaparr/Reaparr/commit/9c9b5223f351974294931d898a791e9edb8b66a1))
* **WebAPI:** Handle inaccessible directories and report capacity per volume ([c76c469](https://github.com/Reaparr/Reaparr/commit/c76c469f94f1cf8ab69a3c551ea781bd80f1888a))
* **WebAPI:** Handle recovered comparison jobs and concurrent scheduling races ([1d967ad](https://github.com/Reaparr/Reaparr/commit/1d967ad0088ef0a8e3ceac241b1569a13deb89e4))
* **WebAPI:** Handle Windows share capacity and preserve download storage failures ([9061e42](https://github.com/Reaparr/Reaparr/commit/9061e428cc7a0d956f3ac676c8fe1a7f0d2c0299))
* **WebAPI:** Harden header authentication and verify pipeline behavior ([59b1378](https://github.com/Reaparr/Reaparr/commit/59b1378c89c0a7e161ead23059cea2e2e08916f2))
* **WebAPI:** Harden Plex account updates and access refresh failures ([e3c9904](https://github.com/Reaparr/Reaparr/commit/e3c9904b4ca31da614f2e1b85b545c9c807869d5))
* **WebAPI:** Harden server deletion job lifecycle, vertical slices, and category enum ([32614c3](https://github.com/Reaparr/Reaparr/commit/32614c3a0d340028b5947e19b8d50e8766208738))
* **Web-UI:** Honor confirmation settings for every selected photo type ([9b7c27b](https://github.com/Reaparr/Reaparr/commit/9b7c27b6d0e06a13438ea3e30950732d553c60c1))
* **WebAPI:** Honor repeat cancellation of restored library syncs ([1a762bd](https://github.com/Reaparr/Reaparr/commit/1a762bd0e2a20cd9cf7a339087898cbc3dfa028e))
* **WebAPI:** Honor single-character terms in media overview searches ([c34b1e6](https://github.com/Reaparr/Reaparr/commit/c34b1e63ec787725afa25e15eaf40f7374cd5b65))
* **WebAPI:** Ignore expired deadlines when waiting for job release ([189dc11](https://github.com/Reaparr/Reaparr/commit/189dc11436d4d6a4423db58b2ba670d41f0656e3))
* **WebAPI:** Ignore unmapped disk space fields in FolderPath test faker ([12d15c3](https://github.com/Reaparr/Reaparr/commit/12d15c39b091eb81a6685d4f1bf30fe8112080c0))
* **WebAPI:** Infer video quality from dimensions and filename when resolution is unusable ([213845e](https://github.com/Reaparr/Reaparr/commit/213845e9f28b5a5374659c8c1ea9e76b7f202435))
* **WebAPI:** Invalidate and schedule only affected library comparisons ([81cd2c5](https://github.com/Reaparr/Reaparr/commit/81cd2c5abc38736852b37831de6dd15e0b89f70d))
* **frontend:** keep background Plex server inspections silent ([1c5d303](https://github.com/Reaparr/Reaparr/commit/1c5d303b3e2322a278d5e0ceea7f56acb08ddc92))
* **WebAPI:** Keep filename match timeouts from aborting library sync ([c231f16](https://github.com/Reaparr/Reaparr/commit/c231f16a4c4978130535d655b18d8b218d28850d)), closes [#784](https://github.com/Reaparr/Reaparr/issues/784)
* **Web-UI:** Keep live speed samples intact during queue snapshot replay ([12b3ee0](https://github.com/Reaparr/Reaparr/commit/12b3ee09b841d0fada56a0c519b7e1a41a8651d4))
* **WebAPI:** Keep media details and TV comparison state scoped to matching items ([479550e](https://github.com/Reaparr/Reaparr/commit/479550e3a9153dc6591021396f477e7af7b275b7))
* **WebAPI:** Keep media queries and pagination scoped to accessible libraries ([6defa73](https://github.com/Reaparr/Reaparr/commit/6defa73a0e5eb38e739bc1ed41e0839ef18ec4d4))
* **WebAPI:** Keep Plex library counts lightweight across all media types ([5bd10ca](https://github.com/Reaparr/Reaparr/commit/5bd10ca89a2533b79383221e687099f8dbcc0dbb)), closes [#770](https://github.com/Reaparr/Reaparr/issues/770)
* **WebAPI:** Keep Quasar notification always on top ([db03d44](https://github.com/Reaparr/Reaparr/commit/db03d44cf5fa94121b61231045ddc0658b74c2ca))
* **Web-UI:** Keep Quasar notifications above popovers and dialogs ([777f9d8](https://github.com/Reaparr/Reaparr/commit/777f9d8ac33bad5d2e8e03ef0508d2e273d5ec5f))
* **WebAPI:** Keep restart metadata scoped to the selected download source ([e843b69](https://github.com/Reaparr/Reaparr/commit/e843b69bc52ee284353a2e3bc443860b0369cb13))
* **WebAPI:** Keep restarting download tasks in Restarting until dispatcher queues them ([9e5e7f3](https://github.com/Reaparr/Reaparr/commit/9e5e7f323484e1551352f157b882e336a4cf7be5))
* **Web-UI:** Keep Sonarr and Radarr deletion errors visible in the confirmation dialog ([2010ddf](https://github.com/Reaparr/Reaparr/commit/2010ddf4a2da8f2c16f0a9a3f1f761584543f2f5))
* **WebAPI:** Keep staged move progress out of published resume offsets ([aa20d80](https://github.com/Reaparr/Reaparr/commit/aa20d80cb20eaa46d1844d7b59e38f4f67c5d745))
* **Web-UI:** Keep the displayed photo aligned with refreshed catalog order ([b6a3ef1](https://github.com/Reaparr/Reaparr/commit/b6a3ef1f12b609019b57abd1169cf9135046672c))
* **WebAPI:** Keep Torznab search results consistent during catalog updates ([b7a4dcb](https://github.com/Reaparr/Reaparr/commit/b7a4dcb0d06c3daf9c42317c8e7ba892c851ca80))
* **WebAPI:** Leave access-denied moves for manual restart ([38289f3](https://github.com/Reaparr/Reaparr/commit/38289f3b3063aa61af0f4b7f123db24b978079ed))
* **WebAPI:** Limit cancellation retries to the observed sync admission ([3ef36af](https://github.com/Reaparr/Reaparr/commit/3ef36af70c5ee7fa22a94f226c91aa97b1017477))
* **WebAPI:** Limit retries on recurring Plex connection probes ([c98481b](https://github.com/Reaparr/Reaparr/commit/c98481bbdb3357d58d77b8ead33babeaf816e7d0))
* **Web-UI:** Load the refreshed photo before neighboring pages arrive ([982ee6f](https://github.com/Reaparr/Reaparr/commit/982ee6fe1d073fd85c77219fce3c7e886d093539))
* **WebAPI:** Log default app user setup failures at origin ([f8d48db](https://github.com/Reaparr/Reaparr/commit/f8d48db19db589ecf9e4daa880a631cd04e94da1))
* **WebAPI:** Log download storage failure origins ([f1ca06b](https://github.com/Reaparr/Reaparr/commit/f1ca06bc2fd14b07f72a0383470aa12e12bc7177))
* **WebAPI:** Map HTTP 429 rate-limit results in ResultDTOMapper ([2ded2b6](https://github.com/Reaparr/Reaparr/commit/2ded2b6123edb9214d0008f5cb031892fa768c65))
* **WebAPI:** Map TV episodes as Plex pages arrive ([c3f67aa](https://github.com/Reaparr/Reaparr/commit/c3f67aaf27b390dbb35256d6dacb4352c2d14834)), closes [#790](https://github.com/Reaparr/Reaparr/issues/790)
* **WebAPI:** Mask private operational fields in PostHog logs while preserving local diagnostics ([7b99fa2](https://github.com/Reaparr/Reaparr/commit/7b99fa207dd7d811cd74721ed49f152c6da9dfbd))
* **WebAPI:** Match background job snapshots to live Quartz payloads ([c990f99](https://github.com/Reaparr/Reaparr/commit/c990f990cf30bda32e48ea75e4606fa4bfba47d0))
* **WebAPI:** Match Unicode media titles outside the structured filter parser ([a118da7](https://github.com/Reaparr/Reaparr/commit/a118da73fd18d17328204efe4c9c2f94c22d7a9a))
* **WebAPI:** Normalize empty webhook headers and isolate notification failures ([43edb3e](https://github.com/Reaparr/Reaparr/commit/43edb3e9a07fe62d8f9262b8f43de0bf5f7a111e))
* **WebAPI:** Normalize Plex media filenames and cover mapping edge cases ([6ba9a50](https://github.com/Reaparr/Reaparr/commit/6ba9a50c28d5dacd1092aed730ec08ae078bd601))
* **WebAPI:** Omit empty webhook headers on creation and delivery ([f24875d](https://github.com/Reaparr/Reaparr/commit/f24875d1881b5bc64fb6e30d3248a0a071b82d85))
* **WebAPI:** Omit sensitive server and network settings from telemetry profile ([1935735](https://github.com/Reaparr/Reaparr/commit/1935735aa70ac121be9a433f91adaab7f10f028f))
* **Web-UI:** Open library views from the photo album menu ([b920d10](https://github.com/Reaparr/Reaparr/commit/b920d103d284f368b28f85caaf0862042dbb81bd))
* **WebAPI:** Pause downloads on filesystem access denial until users resume them ([c1b4f63](https://github.com/Reaparr/Reaparr/commit/c1b4f631f9817a722323c421526d05e40a926cd0))
* **WebAPI:** Pause wrapped storage access denials without capturing permission exceptions ([299bcd9](https://github.com/Reaparr/Reaparr/commit/299bcd9fd3c6033581d2abb2ce6ee5e0c5db4321))
* **WebAPI:** Preserve account identity and access during Plex refreshes ([953b233](https://github.com/Reaparr/Reaparr/commit/953b2330723c7759a15365a9b70f8a042ad14477))
* **WebAPI:** Preserve active download files during restart and deletion ([cb5edd6](https://github.com/Reaparr/Reaparr/commit/cb5edd6b5e50bdfabd439d83516eb8a8a2c40231))
* **WebAPI:** Preserve caller locations across nested and merged result exceptions ([b2501d9](https://github.com/Reaparr/Reaparr/commit/b2501d95dee40b2b0a92bca92f1a192e4286e7c6))
* **WebAPI:** Preserve completed files when removing repeat downloads ([2e8562c](https://github.com/Reaparr/Reaparr/commit/2e8562c697dc814695275029019d63edfab9f528))
* **WebAPI:** Preserve consented startup failure traces before identity loading ([c0a9523](https://github.com/Reaparr/Reaparr/commit/c0a95232cfb5484740585735a382ee222f70b95c))
* **WebAPI:** Preserve download history across media types ([564fc94](https://github.com/Reaparr/Reaparr/commit/564fc947f6e61d8565ba061d247060a909f99d67))
* **WebAPI:** Preserve download ownership across pause, restart and recovery ([685c6dd](https://github.com/Reaparr/Reaparr/commit/685c6dd854cf805486b6a1626b62fa2e7950976b))
* **WebAPI:** Preserve download state across pause, stop, restart and recovery ([0128a51](https://github.com/Reaparr/Reaparr/commit/0128a5134b607a533d09e036cab89d938f4aff0a))
* **WebAPI:** Preserve explicit request timeouts in API responses ([5542028](https://github.com/Reaparr/Reaparr/commit/55420288b3f5d76d9836b8c7cb19e0608463ad2b))
* **WebAPI:** Preserve independent concurrent folder edits ([96541af](https://github.com/Reaparr/Reaparr/commit/96541aff4537f43397faedab04c7ffb0f1ca8b71))
* **WebAPI:** Preserve library access and sync state across cancellation ([7f1b289](https://github.com/Reaparr/Reaparr/commit/7f1b289781854a3a5dc891bf58eb6465ad3deae0))
* **WebAPI:** Preserve move checkpoints and distinguish manual resumes from retries ([c1dd316](https://github.com/Reaparr/Reaparr/commit/c1dd316e8bd01c7073c20fe806ae03d13bf6219e))
* **WebAPI:** Preserve pending sync cancellations through startup recovery ([fff6543](https://github.com/Reaparr/Reaparr/commit/fff6543420d2d7e88497532c70840ec199d8ff2e))
* **WebAPI:** Preserve queue deadlines and download client failures across job handoffs ([aed7327](https://github.com/Reaparr/Reaparr/commit/aed7327c991e0a14741b78ce33060afa4949bed5))
* **WebAPI:** Preserve restored library syncs across cancelled checks ([632957c](https://github.com/Reaparr/Reaparr/commit/632957c52f051f8b3551aa6595fbac3d2f7885d3))
* **WebAPI:** Preserve result details when logging failures ([9ec94ab](https://github.com/Reaparr/Reaparr/commit/9ec94abab73061215107760615b538d933ec106e))
* **WebAPI:** Preserve retry cooldowns until downloads make progress ([b00392b](https://github.com/Reaparr/Reaparr/commit/b00392b6c63428c0a24f058c888827fc0b44cede))
* **WebAPI:** Preserve sanitized call sites from text-only exception stacks ([2405d2f](https://github.com/Reaparr/Reaparr/commit/2405d2f96731ebab873cece9dc43d227490ae179))
* **WebAPI:** Preserve server connections on partial Plex discovery and filter tokenless entries ([9544ebd](https://github.com/Reaparr/Reaparr/commit/9544ebd3ead6121ad3462cde06c611a884cdaf13))
* **WebAPI:** Preserve usable server credentials from either Plex resource view ([fb0e91c](https://github.com/Reaparr/Reaparr/commit/fb0e91ce15e0c90e2ae8bac2f8e49c2917062c2f))
* **WebAPI:** Propagate library comparison cancellations as logged results ([17fe03b](https://github.com/Reaparr/Reaparr/commit/17fe03b3ee1bdfead03b686cf528fe2c15354de4))
* **WebAPI:** Propagate non-duplicate scheduler errors from ExecuteJobs ([a7d0ad6](https://github.com/Reaparr/Reaparr/commit/a7d0ad660f7b4d8b6b2f636800f845d4cf713483))
* **WebAPI:** Protect download files during deletion and disabled-library stops ([f1254cc](https://github.com/Reaparr/Reaparr/commit/f1254cc3f860ea7c9579a8a4ebda7cb4c976eb71))
* **WebAPI:** Protect download output paths and resumable file transfers ([634fc83](https://github.com/Reaparr/Reaparr/commit/634fc83786012754981a3b21423677ace721295f))
* **WebAPI:** Protect download state and task identity across persistence boundaries ([dea0c70](https://github.com/Reaparr/Reaparr/commit/dea0c70c23fce26aa7a6d984e2ce26578daeccf6))
* **WebAPI:** Protect folder assignments and restore library defaults safely ([4f128ea](https://github.com/Reaparr/Reaparr/commit/4f128ea708cfbdf1bd9b117936c9d71ec2cebd13))
* **WebAPI:** Protect native PostHog exception details while preserving diagnostic stacks ([be4e65f](https://github.com/Reaparr/Reaparr/commit/be4e65faf5b12eec539341c193ace2a5ce2a1a35))
* **WebAPI:** Protect resumable moves and unrelated destination files ([9d285fd](https://github.com/Reaparr/Reaparr/commit/9d285fd041d35aed21ed35d1d2da49f2e6eb8a6a))
* **WebAPI:** Protect settings during configuration loading and legacy migration ([b3d30e6](https://github.com/Reaparr/Reaparr/commit/b3d30e6c0d8f2078dab6f7edc5ae878e8dafd730))
* **WebAPI:** Protect shared Plex access during account and server changes ([7d3d8ea](https://github.com/Reaparr/Reaparr/commit/7d3d8ea458a13b1ac0434db11e573027b9ea01cb))
* **WebAPI:** Protect staging files across the download-to-move handoff ([d4db824](https://github.com/Reaparr/Reaparr/commit/d4db824ba1b52c9f4ee3e6217be828a3074b38c3))
* **WebAPI:** Publish download deletions even when parent loading fails ([588006b](https://github.com/Reaparr/Reaparr/commit/588006b52f0f05a6491e6a21c0f3144707a05592))
* **WebAPI:** Publish new media files only after the transfer completes ([352dc09](https://github.com/Reaparr/Reaparr/commit/352dc099dcf0f375d8bcca4b69e2b617d1278a97))
* **WebAPI:** Queue Other Videos with custom destinations without a saved folder ID ([aacb4c4](https://github.com/Reaparr/Reaparr/commit/aacb4c4fec0b56c8c659c95e9dbce26b2fa51006)), closes [#788](https://github.com/Reaparr/Reaparr/issues/788)
* **WebAPI:** Recheck the download queue when a failed job is still registered ([03d17fc](https://github.com/Reaparr/Reaparr/commit/03d17fcec01730d393dbd057c424e242213b665b))
* **WebAPI:** Reconcile scheduled downloads and pending progress updates ([661fbed](https://github.com/Reaparr/Reaparr/commit/661fbedd343fa79e8fe9dac35712c3661b49d84d))
* **Web-UI:** Recover from stale startup module loads on splash overlay ([915188d](https://github.com/Reaparr/Reaparr/commit/915188d806846aef3f7c1e7d6cb439b68cbc767e))
* **WebAPI:** Recover interrupted Plex server deletions on startup ([f30cc89](https://github.com/Reaparr/Reaparr/commit/f30cc8975567af7e384c564c7d0ea551e883addc))
* **WebAPI:** Reject empty images and verify photo browsing boundaries ([07550e9](https://github.com/Reaparr/Reaparr/commit/07550e9b9445dea4bcc41dc536e579227b59343f))
* **WebAPI:** Reject incomplete Plex inventories before reconciliation ([2467615](https://github.com/Reaparr/Reaparr/commit/2467615e0ea86d135944ae8aca44acf475a20ac3))
* **WebAPI:** Reject inconsistent Plex page totals and unprogressed pages during sync ([706c33a](https://github.com/Reaparr/Reaparr/commit/706c33a547e0ee5533837da791570e4753837ea2))
* **WebAPI:** Reject mismatched download selections and deduplicate media parts ([939a626](https://github.com/Reaparr/Reaparr/commit/939a626845ab1218e571a0dded14b6e348cdcc44))
* **WebAPI:** Reject stale library sync firings before processing ([ca28718](https://github.com/Reaparr/Reaparr/commit/ca2871860aee243cb6d326ccd4d7ac7f6970b6b2))
* **WebAPI:** Release shared photo partials when all owners are selected ([cf8b265](https://github.com/Reaparr/Reaparr/commit/cf8b2657a44946c43397b9d134d8610aef9e737e))
* **WebAPI:** Remove owned partials when a download has already stopped ([e5dd547](https://github.com/Reaparr/Reaparr/commit/e5dd5477aaebeb0fb5ba9a437c54c4a07e2dac4e))
* **Web-UI:** Report failed server pauses as well as resumes ([ca0dd6c](https://github.com/Reaparr/Reaparr/commit/ca0dd6c077298efe2ded709fd723bc69ed77e52b))
* **Web-UI:** Report Plex server discovery failures for the newly created account ([086d755](https://github.com/Reaparr/Reaparr/commit/086d7551b531d2c0f44543aededa707db788d4bb))
* **WebAPI:** Report retained download filenames to Radarr and Sonarr ([aff597e](https://github.com/Reaparr/Reaparr/commit/aff597e572b7f195b851547c7da1434a734cac99))
* **Web-UI:** Report unconfirmed download log deletion ([04fc279](https://github.com/Reaparr/Reaparr/commit/04fc27995ba0549cb4eef9234ae7ded2831a34ad))
* **Web-UI:** Require library and server access on the same account ([d1639f5](https://github.com/Reaparr/Reaparr/commit/d1639f51976149ec7055f488ef93771b114c4bf5))
* **WebAPI:** Reserve download output paths until direct and DASH writers close ([6cd2451](https://github.com/Reaparr/Reaparr/commit/6cd2451dba33290ca25be04819db77c406f40df9))
* **WebAPI:** Reserve time for the next Plex attempt before honoring Retry-After ([44a40af](https://github.com/Reaparr/Reaparr/commit/44a40af6955828fbc570d0d0855be78c36d92a19))
* **WebAPI:** Reset paused photo progress when staging is deleted ([37ef1d0](https://github.com/Reaparr/Reaparr/commit/37ef1d01b5706a0a4848def99c1fd14cf528161c))
* **WebAPI:** Resolve AppHost unit test compile error and InspectCode warnings ([02b8b71](https://github.com/Reaparr/Reaparr/commit/02b8b719ac38031d5a38b4cbd36de350c406e6fc))
* **WebAPI:** Resolve corrected download folders when resuming invalid paths ([5df02e3](https://github.com/Reaparr/Reaparr/commit/5df02e3c414b8fa77835a122a8a1bbe66982db74))
* **Web-UI:** Resolve ESLint errors in telemetry tests ([53aa000](https://github.com/Reaparr/Reaparr/commit/53aa000eccf305c3aa7ab4cb94ac68828721b6c6))
* **WebAPI:** Resolve selected Plex versions and parts before streaming ([253285a](https://github.com/Reaparr/Reaparr/commit/253285aebe387c38d26bf0e9789ff39a4bde6832))
* **WebAPI:** Respect bounded Retry-After delays for Plex requests ([99f63e8](https://github.com/Reaparr/Reaparr/commit/99f63e8f54f27f8e1d06f7479810082fdc591fd0))
* **WebAPI:** Respect disabled Plex accounts and verify access refresh outcomes ([aa0b68b](https://github.com/Reaparr/Reaparr/commit/aa0b68b455b9a1204c80e98f7365fb4e8768243c))
* **Web-UI:** Respect server name privacy in download failure notifications ([0b4697f](https://github.com/Reaparr/Reaparr/commit/0b4697fd6f89531b9ac6aa7ebe2a6b6e3849e5bf))
* **WebAPI:** Restart paused overwrites when no bytes were copied ([217a1cc](https://github.com/Reaparr/Reaparr/commit/217a1cc9a520dc315ec6f39dab45d8d5e3485611))
* **WebAPI:** Restart stale partial downloads after checking storage availability ([ab8c86a](https://github.com/Reaparr/Reaparr/commit/ab8c86aa92f60c6023421232a7abdb0a666961d7))
* **WebAPI:** Restore provisional download queue entries after scheduling failures ([ca58aab](https://github.com/Reaparr/Reaparr/commit/ca58aabc682dbbbcdeb9c6608f2d9f41c7328184))
* **Web-UI:** Restore Resume for paused servers on the Downloads page ([1357b4b](https://github.com/Reaparr/Reaparr/commit/1357b4be7f97c75c70f9bf672b1b0ec0076514b1))
* **Web-UI:** Restrict automatic PostHog properties to safe browser and interaction details ([6c7a180](https://github.com/Reaparr/Reaparr/commit/6c7a18006e28edc53c3401e5f5d3dc4543a05ef1))
* **WebAPI:** Restrict download deletion and completed task cleanup ([c04ee83](https://github.com/Reaparr/Reaparr/commit/c04ee8324034b283fee2bad239d6f51cf757eb72))
* **WebAPI:** Restrict sensitive properties in telemetry events and download activities ([36800f8](https://github.com/Reaparr/Reaparr/commit/36800f8c3ffb3fc57fa4ec036aca78de45b28e0c))
* **WebAPI:** Resume interrupted file moves from verified destination bytes ([f0ad88c](https://github.com/Reaparr/Reaparr/commit/f0ad88c36587984039f63d7c27b1ff27396d9df3)), closes [#680](https://github.com/Reaparr/Reaparr/issues/680)
* **WebAPI:** Retain incomplete sync cancellations after account replacement ([234a51d](https://github.com/Reaparr/Reaparr/commit/234a51d283fedc0a1a30fc461ea8cfd09b628e99))
* **WebAPI:** Retry failed overwrites without mistaking the original for copied bytes ([a823ee8](https://github.com/Reaparr/Reaparr/commit/a823ee810ca7d405e0bf4da12418b5166c4ec3e1))
* **WebAPI:** Retry failed scheduled pauses before the next opening ([6f03968](https://github.com/Reaparr/Reaparr/commit/6f03968a4be3aa8f171cdc6aec81a349692859bc))
* **WebAPI:** Retry timed queue checks after failed server lookups ([ad3af79](https://github.com/Reaparr/Reaparr/commit/ad3af791cbc0ac0cc1ab710f84e730259308e996))
* **WebAPI:** Return 504 for upstream request timeouts ([502d1ff](https://github.com/Reaparr/Reaparr/commit/502d1ffd231ad9cf97e0bf1daf9941a79514a441))
* **Web-UI:** Sanitize PostHog exceptions while retaining source map identifiers ([601a044](https://github.com/Reaparr/Reaparr/commit/601a044427bb9a976cd9d11e61b73a07cc4a24aa))
* **WebAPI:** Scope download cleanup and deletion to selected tasks ([7911072](https://github.com/Reaparr/Reaparr/commit/7911072fb844fca7ec7392ca9c6a78caabb41370))
* **WebAPI:** Scope download history to the requested task hierarchy ([e26bd61](https://github.com/Reaparr/Reaparr/commit/e26bd61703c9603c42e37955d93c8635ca24e96c))
* **WebAPI:** Scope library refreshes and sync queue cancellation ([e3d01a7](https://github.com/Reaparr/Reaparr/commit/e3d01a71be4655665322349831cef8ed9281ff6e))
* **WebAPI:** Scope media queries and metadata filters to the selected library ([f95880f](https://github.com/Reaparr/Reaparr/commit/f95880f4f3303857044466ac2661cb90f0c316c3))
* **Web-UI:** Scope OTP placeholder styles to AccountVerificationCodeDialog ([e553ae5](https://github.com/Reaparr/Reaparr/commit/e553ae5d83eade3eb26570a7f711971a16ef0bdb))
* **WebAPI:** Scope server access and library discovery to eligible records ([d578eaf](https://github.com/Reaparr/Reaparr/commit/d578eafd71fae3d1ec9b734c8130526269bbff1d))
* **WebAPI:** Send large Discord changelogs as Markdown attachments ([abfc9a7](https://github.com/Reaparr/Reaparr/commit/abfc9a7b3e5a63da0ee4ea640b6cae757e4843f5)), closes [#769](https://github.com/Reaparr/Reaparr/issues/769)
* **Web-UI:** Separate schedule types and remove unused start translations ([9dfbfa2](https://github.com/Reaparr/Reaparr/commit/9dfbfa2291f610d5d4a9a6e97176cfbb0345cbd2))
* **WebAPI:** Serialize download admission and wake partially admitted batches ([85b590d](https://github.com/Reaparr/Reaparr/commit/85b590daa46d309c954560dc9d28129efa1cfa89))
* **WebAPI:** Serialize stale resume resets with buffered download progress ([be62b53](https://github.com/Reaparr/Reaparr/commit/be62b5366b8c2c9a1ab06185d831bf06a1e0b764))
* **Web-UI:** Skip server discovery for newly disabled accounts ([ca58a0b](https://github.com/Reaparr/Reaparr/commit/ca58a0b62293d63a05e82956c3e53c03dbb62f14))
* **WebAPI:** Skip stale music libraries at comparison scheduling and dispatch ([88a4114](https://github.com/Reaparr/Reaparr/commit/88a4114d8d725fd375c3bde7cc82fb4edc11edd3))
* **WebAPI:** Stop retrying direct transfers when Plex returns not found ([be9172b](https://github.com/Reaparr/Reaparr/commit/be9172be14abb98cce8dba28c91ba9f9403f63f3))
* **WebAPI:** Stream the selected Other Videos original by media and part ID ([e8ef9bb](https://github.com/Reaparr/Reaparr/commit/e8ef9bb68f4c7a3c5157e1c6c1c961311050053f))
* **WebAPI:** Strengthen library synchronization and media overview coverage ([0d9cf3b](https://github.com/Reaparr/Reaparr/commit/0d9cf3b0aa9faa6bd49b2bf07bdd73af13ef0591))
* **WebAPI:** Strip private HTTP details from traces while preserving route and failure diagnostics ([7cd5dd1](https://github.com/Reaparr/Reaparr/commit/7cd5dd10d3b81f04ee9d37aca5e52fb4a4b06ec6))
* **Web-UI:** Surface failed reconciliation after server download commands ([c8fa7be](https://github.com/Reaparr/Reaparr/commit/c8fa7bed113b3469003d37e3c38a9147eaa50d90))
* **WebAPI:** Sync each Plex library with an authorized account ([f9bbbb4](https://github.com/Reaparr/Reaparr/commit/f9bbbb4820857fc43b56d13823086370e70e72b6))
* **WebAPI:** Sync Plex libraries across all eligible accounts ([18f2eb4](https://github.com/Reaparr/Reaparr/commit/18f2eb45be6ab218606167798e71828be157ed99)), closes [#789](https://github.com/Reaparr/Reaparr/issues/789)
* **WebAPI:** Tolerate player entries and tokenless servers in Plex discovery ([b35f198](https://github.com/Reaparr/Reaparr/commit/b35f1980b1a24c67e3f7d0d8c29b79503e354f65))
* **Web-UI:** Track server restore refresh subscription in serverStore ([d880389](https://github.com/Reaparr/Reaparr/commit/d880389ae853651ad1bae0463653356f4509ec6a))
* **Web-UI:** Use deletion category enum and unique row selectors in background activity ([5df5b0c](https://github.com/Reaparr/Reaparr/commit/5df5b0c03549198bb2b20b6f0aa98e285493e540))
* **Web-UI:** Use lint-safe server cleanup and deletion request handling ([775bd17](https://github.com/Reaparr/Reaparr/commit/775bd1701b774c32e09d1701c564dcca2a543699))
* **WebAPI:** Use post-stop progress when preserving plain download files ([f8b4ed9](https://github.com/Reaparr/Reaparr/commit/f8b4ed95ba6cc45497c6f771faab1f502d25f142))
* **WebAPI:** Use Result.Try in Quartz batch scheduling and direct resume lookup ([6bc18d1](https://github.com/Reaparr/Reaparr/commit/6bc18d14f8152af9b02f4b2c27dfb4d2b1e2d0bf))
* **Web-UI:** Use the registered account alias for the server owner ([a1e2874](https://github.com/Reaparr/Reaparr/commit/a1e2874fc06826ed9931241311138e7db67043f1))
* **WebAPI:** Validate download roots before appending media directories ([d8a1e5e](https://github.com/Reaparr/Reaparr/commit/d8a1e5e0d2549d3018134fa614b377a3040bd30e))
* **WebAPI:** Validate folder paths and protect referenced destinations ([8a4c61c](https://github.com/Reaparr/Reaparr/commit/8a4c61c800ceee25a4f720d5a6791c0a2be36f46))
* **WebAPI:** Validate Plex connection hosts and isolate server status checks ([ee5b852](https://github.com/Reaparr/Reaparr/commit/ee5b8520bcc4be128fd847c0c3d59702cbab768e))
* **WebAPI:** Validate Radarr and Sonarr destination assignments ([cf15cb2](https://github.com/Reaparr/Reaparr/commit/cf15cb2292dbb1505538d6daea6febcc9f444015))
* **WebAPI:** Validate Torznab category filters and feed selection ([469af1b](https://github.com/Reaparr/Reaparr/commit/469af1bd66e95ff747746fdd18e1d823fff4bf17))
* **WebAPI:** Verify Plex server identities and keep shared URLs per server ([dbbf0dc](https://github.com/Reaparr/Reaparr/commit/dbbf0dc21baf5b474e816e3fec1a29fd179d1e1e)), closes [#793](https://github.com/Reaparr/Reaparr/issues/793)
* **WebAPI:** Warn when Quartz cannot acquire scheduled triggers ([b32632b](https://github.com/Reaparr/Reaparr/commit/b32632b364cc1b8982448acc469bb9cf76ec9520)), closes [#757](https://github.com/Reaparr/Reaparr/issues/757)
* **Web-UI:** Warn when Sonarr or Radarr deletion is unconfirmed ([57a1321](https://github.com/Reaparr/Reaparr/commit/57a1321637407c28fa18e52a4901fe1793cfe99f))


### Features

* **WebAPI:** Add GetPlexServerLocationCommandHandler to estimate server location based on public address ([22ae705](https://github.com/Reaparr/Reaparr/commit/22ae705bc2ce26530da94b3699d0ca2b34283fab))
* **Web-UI:** Add per-server download schedules and pause controls ([8c6de17](https://github.com/Reaparr/Reaparr/commit/8c6de171c29b0140e405f1de136369caaf1be12c)), closes [#779](https://github.com/Reaparr/Reaparr/issues/779)
* **WebAPI:** Add telemetry reporting preference and update related DTOs and settings ([bfe038b](https://github.com/Reaparr/Reaparr/commit/bfe038bb25240aae8058345360c203bb42b17472))
* **Web-UI:** Add usage and error reporting preference to Advanced settings ([03e891e](https://github.com/Reaparr/Reaparr/commit/03e891eaa0c750a58b7067b9aed848ccd5af900b))
* **WebAPI:** Allow individual server to have separate download schedules ([63f1f9b](https://github.com/Reaparr/Reaparr/commit/63f1f9b15f4fae8ba5bcbcc7dcda748cb5db7efa))
* **WebAPI:** Enforce server-wide pauses and local download windows ([ede31ea](https://github.com/Reaparr/Reaparr/commit/ede31ea8e658649e171022f6ed2a43edf9260ecd)), closes [#779](https://github.com/Reaparr/Reaparr/issues/779)
* **Web-UI:** Gate browser telemetry initialization and live toggle on settings ([9162a7e](https://github.com/Reaparr/Reaparr/commit/9162a7ec20b76dfbf309383b3abf7d957723d00b))
* **Telemetry:** Implement disable toggle for telemetry ([c96f91b](https://github.com/Reaparr/Reaparr/commit/c96f91be52fd78c37385faeb1b38505e2e6064c2))
* **WebAPI:** Implement GetPlexServerLocation and GetPlexServerCapabilities endpoints with corresponding commands and DTOs ([58817ec](https://github.com/Reaparr/Reaparr/commit/58817ec4b88e93895db86b1d9fecd58b78843113))
* **Web-UI:** Show downloaded size and queue ETA per server ([2ce5747](https://github.com/Reaparr/Reaparr/commit/2ce574734cb40386b4d3fb22815add55a7a2becd)), closes [#774](https://github.com/Reaparr/Reaparr/issues/774)
* **Web-UI:** Show Plex server location, capabilities and account access in the server dialog ([f0139aa](https://github.com/Reaparr/Reaparr/commit/f0139aad7dd3b0c3d29f4e6fc3a2a3e048f10f73))
* **Web-UI:** Track server deletions and display the stored Plex pass ([58cbc74](https://github.com/Reaparr/Reaparr/commit/58cbc7491195a64d5763e1f7dfdadeaea2e15e4c))
* **Web-UI:** Unify weekly download schedules and remove manual server speed limits ([0718095](https://github.com/Reaparr/Reaparr/commit/071809591942ef0172743af4f2bd20572fa77d8d))


### Performance Improvements

* **WebAPI:** Avoid SQLite writes for existing library metadata ([d706ce3](https://github.com/Reaparr/Reaparr/commit/d706ce387e298f5ace28a4c71201dd10515bdfcc))
* **WebAPI:** Build TV parent lookups without duplicate inventory lists ([ab23cb1](https://github.com/Reaparr/Reaparr/commit/ab23cb19b97f2186cef0558506fa590bb1150d16))
* **WebAPI:** Match TV and music libraries before taking the SQLite write lock ([d058059](https://github.com/Reaparr/Reaparr/commit/d058059d4bd51438e6648070129a386e5cd1c172))
* **WebAPI:** Reduce SQLite cascade work during Plex server deletion ([1158c70](https://github.com/Reaparr/Reaparr/commit/1158c705351ae722668eac730172e9dec19bac2d)), closes [#773](https://github.com/Reaparr/Reaparr/issues/773)
* **WebAPI:** Release raw episode metadata as TV sync maps it ([f52eb3c](https://github.com/Reaparr/Reaparr/commit/f52eb3c5219d3ded7206e9efab6d66540413f998))
* **WebAPI:** Release raw Plex DTOs incrementally across library sync mappers ([ce1ca97](https://github.com/Reaparr/Reaparr/commit/ce1ca97ec9ee53e5d64efbfa102749f78357da3c))
* **Application:** Reset TV libraries without loading the old hierarchy ([08d6d70](https://github.com/Reaparr/Reaparr/commit/08d6d70d4856f3f17125ca8bf5424b67cb631f89))

# [1.0.0](https://github.com/Reaparr/Reaparr/compare/v0.40.0...v1.0.0) (2026-12-18)


### Bug Fixes

* **Web-UI:** Accept only current directory lookup results ([4dd78af](https://github.com/Reaparr/Reaparr/commit/4dd78affcad5561f16aad53c4ac4e60bf50b788b))
* **WebAPI:** Accept string photo selections in download previews ([bf47833](https://github.com/Reaparr/Reaparr/commit/bf478334b80d03bb3cb0e0f26743b43fa2c451aa))
* **WebAPI:** Acknowledge inspections that are already scheduled ([45d79f2](https://github.com/Reaparr/Reaparr/commit/45d79f294f917cbe39b13937015a7fc0cab772c5))
* **WebUI:** Added the missing library types to the statistics overview ([2b7afde](https://github.com/Reaparr/Reaparr/commit/2b7afdefeb9e3426531481cbfc1908e3bc2359c3))
* **WebAPI:** Address CodeRabbit review findings ([6211c83](https://github.com/Reaparr/Reaparr/commit/6211c83c50632ff10b57568f7cdb592b41dfa47e))
* **WebAPI:** Address downloader review findings and regression coverage ([f33e1f4](https://github.com/Reaparr/Reaparr/commit/f33e1f49d6a49a09d62fa80b6659808af087f3ca))
* **WebAPI:** Address Plex review findings and vulnerable dependencies ([e9d9ef8](https://github.com/Reaparr/Reaparr/commit/e9d9ef820c758184e55258797968dfd85137918b))
* **WebAPI:** Adjust handling of media refresh to prevent overwriting non-unique rating keys ([0025bb6](https://github.com/Reaparr/Reaparr/commit/0025bb6607d9d325560b30c4bd20d901bfe37d73))
* **Web-UI:** Advance active access intervals on chart refresh ([ed54ec6](https://github.com/Reaparr/Reaparr/commit/ed54ec6934d14859d7e67f1abf197569868e4b3a))
* **WebAPI:** Advance downloads when the move queue check fails ([6194359](https://github.com/Reaparr/Reaparr/commit/61943596af0cf8a9216a26828bc924ec925c75d7))
* **WebAPI:** Aggregate parallel library refresh results safely ([cde3c4d](https://github.com/Reaparr/Reaparr/commit/cde3c4d54fe81a84315d26e65ce1953c43975a70))
* **WebAPI:** Align direct download targets and preserve legacy resume paths ([d677e90](https://github.com/Reaparr/Reaparr/commit/d677e902e829b659cb5a726022ac09b15b4083b9))
* **Web-UI:** Align download requests with current API contracts ([75c825c](https://github.com/Reaparr/Reaparr/commit/75c825c33a5e4d1e23c053fbb17ab9f4e63958d7))
* **Web-UI:** Align media quality contracts and browser workflows ([818f9f9](https://github.com/Reaparr/Reaparr/commit/818f9f9aa0b426a44aa2a567a0c18af66920c783))
* **Web-UI:** Align overview metadata with library visibility ([136bc3e](https://github.com/Reaparr/Reaparr/commit/136bc3ecaa9dabdee131313722f052d381adfbef))
* **WebAPI:** Align storage notifications with folder observations ([342edc9](https://github.com/Reaparr/Reaparr/commit/342edc957d8e2169a41762dee3f9b1b0fa5fc487))
* **WebAPI:** Align tests with updated result contracts ([f741cd5](https://github.com/Reaparr/Reaparr/commit/f741cd59b5b755038ea58322ae0ca5938c840482))
* **WebAPI:** Allow comparison invalidation after jobs disappear ([badf44c](https://github.com/Reaparr/Reaparr/commit/badf44c1d58a41db6763bc65696542eb94649e8f))
* **WebAPI:** Allow draft release verification ([baa1eff](https://github.com/Reaparr/Reaparr/commit/baa1efff96ccf26731d6c7b0991c8130c91b3a40))
* **WebAPI:** Allow draft release verification ([9c82446](https://github.com/Reaparr/Reaparr/commit/9c824461bd26164e5fc192151df6c3c2211ccc9d))
* **WebAPI:** Allow forced refresh of TV libraries with duplicate rating keys ([97647ef](https://github.com/Reaparr/Reaparr/commit/97647ef20fad28f062de373dc7d29bc9b98d3c74))
* **WebAPI:** Allow queue progression after a download enters the move phase ([1756f69](https://github.com/Reaparr/Reaparr/commit/1756f6945d77b0610ab72df39c8ddee282fe0388))
* **WebAPI:** Allow Torznab episode searches across seasons ([2d993a7](https://github.com/Reaparr/Reaparr/commit/2d993a7cc1a3b2565f5bdc297a5c41568789afd1))
* **WebAPI:** Allow zero-byte download directory validation ([1e6903c](https://github.com/Reaparr/Reaparr/commit/1e6903c05fad659016e8e3ceb5bd49aeef1366f1))
* **Web-UI:** Apply deferred visibility changes when library reads resume ([7efb4e9](https://github.com/Reaparr/Reaparr/commit/7efb4e92926c5c2d882d8914d920bb8012a5e43e))
* **WebAPI:** Apply probe deadlines to Plex denial bodies ([a4af827](https://github.com/Reaparr/Reaparr/commit/a4af827b6dd366f91b0c32dd25cfde32ad4c2af3))
* **Web-UI:** Apply the first server connection check status ([0f79b15](https://github.com/Reaparr/Reaparr/commit/0f79b15509b6a0718d4ae3d1e602ce61c4d33b01))
* **Web-UI:** Apply updates only after successful downloads ([d9e38dc](https://github.com/Reaparr/Reaparr/commit/d9e38dc4384b5d7446a5d3068ce0d690f87234fc))
* **Web-UI:** Authenticate deferred PostHog source-map injection ([5c247c1](https://github.com/Reaparr/Reaparr/commit/5c247c189b776c38faf60edf05919a237f501f76))
* **WebAPI:** Authenticate trusted headers on the current request ([c115c22](https://github.com/Reaparr/Reaparr/commit/c115c22bc50b07ab1ac29fbd655f4423f873fb85))
* **WebAPI:** Avoid InspectCode stalls on large title collections ([#726](https://github.com/Reaparr/Reaparr/issues/726)) ([4fe3e9f](https://github.com/Reaparr/Reaparr/commit/4fe3e9fd9d242d037913ad73f33adaf125ddf25b))
* **WebAPI:** Avoid InspectCode stalls on large title collections ([3ab599c](https://github.com/Reaparr/Reaparr/commit/3ab599cce998206b692dd30a02b6697ae2418db2))
* **WebAPI:** Avoid logging propagated library sync failures repeatedly ([12a1012](https://github.com/Reaparr/Reaparr/commit/12a1012db42e4c49634c047207a2714f12fb10c2))
* **WebAPI:** Avoid repeating delivered update alerts ([e2aa9eb](https://github.com/Reaparr/Reaparr/commit/e2aa9eb8f11f15a201152f1bc949ad19582913a5))
* **WebAPI:** Avoid shadowing connection reconciliation locals ([bd2671c](https://github.com/Reaparr/Reaparr/commit/bd2671c63314f83070505bee5beb2275a60ee431))
* **WebAPI:** Await complete Seq export in SignalR regression ([1216d30](https://github.com/Reaparr/Reaparr/commit/1216d30d82144deb0e42ac55928df6b93458e91c))
* **WebAPI:** Await DASH terminal persistence and process shutdown ([50bacde](https://github.com/Reaparr/Reaparr/commit/50bacde402d8f05a1ac617387c2e99c891711c18))
* **WebAPI:** Await persisted library refresh convergence ([b1d3c9f](https://github.com/Reaparr/Reaparr/commit/b1d3c9fb7e730e731a8ab3a1f8ef5e1185107ee4))
* **WebAPI:** Await Quartz initialization before querying jobs or registering listeners ([84772d6](https://github.com/Reaparr/Reaparr/commit/84772d6ff028717c318775044e13409d4f5be8a5))
* **Web-UI:** Bind connection test feedback to the tested address ([62727cb](https://github.com/Reaparr/Reaparr/commit/62727cb7a725c9d279dcfa8a488e9f6ebbdc0865))
* **Web-UI:** Bind photo viewer actions to the displayed slide ([571b32d](https://github.com/Reaparr/Reaparr/commit/571b32d144c803fd0da496d8824bc2e097f17c68))
* **WebAPI:** Bind token validation writes to saved credentials ([592b215](https://github.com/Reaparr/Reaparr/commit/592b215a2fbf9aae423d53f9fbeb550726ac7c16))
* **WebAPI:** Block active content in proxied Plex image responses ([2269299](https://github.com/Reaparr/Reaparr/commit/226929998ec51d67ab19f3dde0a3966cd62125a6))
* **WebAPI:** Block disabling sources with unfinished downloads ([a69075b](https://github.com/Reaparr/Reaparr/commit/a69075b6e272bb7e28478fd29e25d52ab8f15949))
* **Web-UI:** Bound access history charts to the selected window ([2436ee7](https://github.com/Reaparr/Reaparr/commit/2436ee70b61ffe6a65befd7008a1b06ef656d1df))
* **WebAPI:** Bound direct download probes and preserve caller cancellation ([afc1a4e](https://github.com/Reaparr/Reaparr/commit/afc1a4ed39aa8199c22506390a3f0ec837e92756))
* **WebAPI:** Bound live log history retention ([135011a](https://github.com/Reaparr/Reaparr/commit/135011a5cb12f3190f53fe4e5e0ee8205a92c860))
* **Web-UI:** Bound media prefetch to the last result page ([1c57ada](https://github.com/Reaparr/Reaparr/commit/1c57adaf50696ff9cd1d6e4dfb844b9ba4a431ec))
* **WebAPI:** Bound SQLite parameters in Plex metadata sync ([eddc54d](https://github.com/Reaparr/Reaparr/commit/eddc54d4a36b4f7271a46026ff5eac0998fcdb8a))
* **WebAPI:** Bound test pipeline and shard Cypress locally ([0c97d3c](https://github.com/Reaparr/Reaparr/commit/0c97d3cd57dae98cda7f030626a9b78dc9f77645))
* **WebAPI:** Build release artifacts before publishing ([e7b7ba8](https://github.com/Reaparr/Reaparr/commit/e7b7ba8746067d3b1d6acb45279927cd0f9279c7))
* **WebAPI:** Build release artifacts before publishing ([e48e6a1](https://github.com/Reaparr/Reaparr/commit/e48e6a13fed839ea04b5a1ac84ac3a6173a9cce3))
* **Web-UI:** Cache thumbnails by requested rendition ([e70757c](https://github.com/Reaparr/Reaparr/commit/e70757ca331795e69f90458f05da47e9098cbd4c))
* **WebAPI:** Cancel library syncs after access loss ([8fd0753](https://github.com/Reaparr/Reaparr/commit/8fd0753f62ee6bc7b0943c4256cb28cf429a65de))
* **Web-UI:** Cancel pending photo selection when clearing ([59a94dc](https://github.com/Reaparr/Reaparr/commit/59a94dc1068d519c3028fdad6609081099cf2d47))
* **Web-UI:** Cancel stale session layout callbacks ([21472ce](https://github.com/Reaparr/Reaparr/commit/21472ce5836c1e4181a22185346300309623aafc))
* **Web-UI:** Cap the animated background rendering resolution ([09973c3](https://github.com/Reaparr/Reaparr/commit/09973c39b8884a0618190542e8a631701a3219c1))
* **Web-UI:** Capture replay images without changing Blob caching ([7c733d4](https://github.com/Reaparr/Reaparr/commit/7c733d4b4057edeab65c40562cec146c677d94a7))
* **WebAPI:** Change permissions from write to read for contents ([35d8f17](https://github.com/Reaparr/Reaparr/commit/35d8f1795d8125c1db239a2a2c7b59b2997b0f44))
* **WebAPI:** Check remaining disk space for resumed downloads ([320844c](https://github.com/Reaparr/Reaparr/commit/320844ce694dbedc9202f36432e06adf6a96163d))
* **WebAPI:** Clamp download and destination filenames within Windows MAX_PATH ([d54fa8d](https://github.com/Reaparr/Reaparr/commit/d54fa8d5458338587a34e90754fa79fa5e57a0b8))
* **WebAPI:** Clamp download and temp filenames to 255-byte component limit ([ea8dce7](https://github.com/Reaparr/Reaparr/commit/ea8dce78eec94f93f673947c88bd59d2c73aa6ce))
* **Web-UI:** Clarify what removing a Plex account deletes ([2886a2b](https://github.com/Reaparr/Reaparr/commit/2886a2bd13beff07552c205987dc651a8de6eb58))
* **WebAPI:** Classify custom LAN connections from their full URL ([bd0441f](https://github.com/Reaparr/Reaparr/commit/bd0441fdf8187198653a75d106625596225d4fcf))
* **WebAPI:** Classify download lifecycle telemetry ([1b97583](https://github.com/Reaparr/Reaparr/commit/1b9758393ea5c557d1e5e4b9157f18855f021856))
* **WebAPI:** Classify offline Plex transport failures as non-exceptional warnings ([b55eada](https://github.com/Reaparr/Reaparr/commit/b55eada6a9aae3ffd85fc4794b4a8768cbbf5f1e))
* **WebAPI:** Classify transient GitHub release failures as non-exceptional warnings ([15f4822](https://github.com/Reaparr/Reaparr/commit/15f4822ac47fd4601f68246f1e653fae87124d7f))
* **WebAPI:** Clean default desktop artifacts while preserving publish output ([079e531](https://github.com/Reaparr/Reaparr/commit/079e53170f1d18d900f359c15cd09ad5cb443d36))
* **WebAPI:** Clean owned paused partials when deleting TV and music parents ([cf30698](https://github.com/Reaparr/Reaparr/commit/cf3069819fdb347480ad0d5a60aa4a67342d9a32))
* **WebAPI:** Clean up failed integration fixture creation ([f3358ed](https://github.com/Reaparr/Reaparr/commit/f3358ed282a87208e6a383499cba65128ad2b576))
* **WebAPI:** Clean up legacy partial downloads without deleting shared files ([3659b69](https://github.com/Reaparr/Reaparr/commit/3659b69b993eb7b9303389109a734e5e38f6239a))
* **Web-UI:** Clear expired sessions and cancel stale requests ([6cd67e6](https://github.com/Reaparr/Reaparr/commit/6cd67e6e8e7f2cbe185cbb56bb0e38ad52744186))
* **WebAPI:** Clear previous token on failed request ([47d7c46](https://github.com/Reaparr/Reaparr/commit/47d7c46a08c7e00bf70a70586111374fa394a037))
* **Web-UI:** Clear route search when resetting media filters ([b1e2b36](https://github.com/Reaparr/Reaparr/commit/b1e2b36ec1c154146c0e6c3027bfe7acbb3b71bf))
* **Web-UI:** Close live connections before resetting a session ([cc37f5d](https://github.com/Reaparr/Reaparr/commit/cc37f5d22a39c13b872a5c2f59764ef2e0e2eba5))
* **Web-UI:** Complete logout after connection teardown fails ([9f84e96](https://github.com/Reaparr/Reaparr/commit/9f84e9685c15206fd56a18dc7d51791f9d15e37d)), closes [#2](https://github.com/Reaparr/Reaparr/issues/2)
* **WebAPI:** Complete revocation bookkeeping when sync cancellation fails ([5fbeaac](https://github.com/Reaparr/Reaparr/commit/5fbeaac9c36033c85c5162d9273d465725a325cf))
* **WebAPI:** Complete ValidatePlexToken integration test subscription contract and JSON options ([dad33e9](https://github.com/Reaparr/Reaparr/commit/dad33e98f396273ce93a4b0fababbf9ff08690d9))
* **WebAPI:** Configure logging sinks independently of telemetry ([9bdb2e9](https://github.com/Reaparr/Reaparr/commit/9bdb2e9127b4fa0b563570ae5db6d56aeeb254e9))
* **WebAPI:** Consume full library refresh requests on successful sync ([2dae55a](https://github.com/Reaparr/Reaparr/commit/2dae55a0b39151454a71589809a836d63131e962))
* **WebAPI:** Continue pausing siblings when a deferred download job has ended ([b44268a](https://github.com/Reaparr/Reaparr/commit/b44268a847e159dcd472f55f81ca30739629c0c5))
* **WebAPI:** Continue Plex paging past duplicate rows ([323a440](https://github.com/Reaparr/Reaparr/commit/323a44060dcbddd83f6cc92ce04b313e583ad73d))
* **WebAPI:** Continue waiting file moves after cancelled work ([97fe3b4](https://github.com/Reaparr/Reaparr/commit/97fe3b426ca21a3bceaf6bd9ffee16bd0bd346d9))
* **WebAPI:** Convert photo previews without native dimensions ([9664ec3](https://github.com/Reaparr/Reaparr/commit/9664ec322cdfbc1b3b7da158a6fe723486be6f90))
* **Web-UI:** Copy selected log entries across filters ([8903af7](https://github.com/Reaparr/Reaparr/commit/8903af7489430233e54e7a15473c44bd997f35b4))
* **Web-UI:** Copy the complete persisted download log ([6df2789](https://github.com/Reaparr/Reaparr/commit/6df27894a9e00fa5b11c2360b9f96ed027916926))
* **Web-UI:** Correct component and Cypress type contracts ([dc53639](https://github.com/Reaparr/Reaparr/commit/dc5363985d5cd4d859b5ca2b792e56fb46bc6e6e))
* **Web-UI:** Correct directory browser lint indentation ([9497035](https://github.com/Reaparr/Reaparr/commit/949703562d3fc05813a262bc8e60082689a340a3))
* **Web-UI:** Correct download source title template indentation ([6b4eeba](https://github.com/Reaparr/Reaparr/commit/6b4eebad702de5afe171c0576f6dc8d3fa1faed0))
* **Web-UI:** Correct generated API types and directory browser tests ([771de77](https://github.com/Reaparr/Reaparr/commit/771de7703bc3631e9b1ecfef5986d589c713ea7e))
* **WebAPI:** Correct migrated Plex CI fixtures and diagnostics ([e007cdf](https://github.com/Reaparr/Reaparr/commit/e007cdf34271aa19bda18d029ab88d82411e0857))
* **WebAPI:** Correct music sync counts and return offline connection diagnostics ([1dc96e8](https://github.com/Reaparr/Reaparr/commit/1dc96e8560b992ec001281105f20b17346fbed62))
* **Web-UI:** Correct notification drawer layout and dismissal ([0c958e8](https://github.com/Reaparr/Reaparr/commit/0c958e8b9cbb1d97922fdbbacf27d15ed8148311))
* **Web-UI:** Correct photo library navigation and refresh presentation ([8a2f663](https://github.com/Reaparr/Reaparr/commit/8a2f663a05ebc46e611843b976231391d99e14b4))
* **Web-UI:** Correct startup splash types ([64acb40](https://github.com/Reaparr/Reaparr/commit/64acb40a797032bc010f07b928a5f12ad9c8e55e))
* **WebAPI:** Correlate PostHog logs with startup traces, queue work and people ([90caccb](https://github.com/Reaparr/Reaparr/commit/90caccbfae86e64be96dad1932a83e00378b90dd))
* **WebAPI:** Correlate Quartz jobs by firing and make SignalR hubs outbound-only ([dceecef](https://github.com/Reaparr/Reaparr/commit/dceecef0bd11fe83ed00a77e80ee2af92d91c030))
* **Web-UI:** Cover the viewport with the sign-in background ([f37ebcf](https://github.com/Reaparr/Reaparr/commit/f37ebcfa970ebf6d2a786954314997fb65252c44))
* **WebAPI:** Decouple desktop instance ownership from the startup thread ([a7739a3](https://github.com/Reaparr/Reaparr/commit/a7739a3923eaae281b6a08bf5956fd23b5130e5e))
* **Web-UI:** Disable animated background on mobile ([3c3534b](https://github.com/Reaparr/Reaparr/commit/3c3534b1c2fe5ea0d343e6583142c0a5fb24349d))
* **Web-UI:** Disable automatic API error popups ([1589c68](https://github.com/Reaparr/Reaparr/commit/1589c68061a946604e8dd2668fa5b804e685836a))
* **Web-UI:** Disable desktop download when no update is available ([21cac04](https://github.com/Reaparr/Reaparr/commit/21cac04a7845cc2917b982636b0848fa7a9f94d0))
* **WebAPI:** Disable forwarded headers when the proxy allowlist has no valid entries ([1eefa70](https://github.com/Reaparr/Reaparr/commit/1eefa70eff6ffad96abb5fc69238632157b7d0f8))
* **WebAPI:** Disable terminal execution for Docker build script ([2f35e96](https://github.com/Reaparr/Reaparr/commit/2f35e963d5b605a99dc7022ad3746133c5c36059))
* **WebAPI:** Discard health checks for replaced Plex URLs ([096119e](https://github.com/Reaparr/Reaparr/commit/096119ee558a925afef72268829922ed0f56af17))
* **Web-UI:** Discard stale download log reads after deletion ([d51b0d6](https://github.com/Reaparr/Reaparr/commit/d51b0d6dc761d47c86669bd7e06b4ce31ab24400))
* **WebAPI:** Discard superseded Plex access validation results ([79d660f](https://github.com/Reaparr/Reaparr/commit/79d660f55dddd8914edadf7604a0ffe18f565183))
* **Web-UI:** Display the authoritative update target version ([8122469](https://github.com/Reaparr/Reaparr/commit/812246904f1e5884fada69b2ca07c4cfa61eda4f))
* **WebAPI:** Dispose application host on returning lifecycle paths ([6c92be6](https://github.com/Reaparr/Reaparr/commit/6c92be6b941ffa04089abdc323d792727ce6004f))
* **WebAPI:** Dispose fixture-owned unit test database contexts ([7962118](https://github.com/Reaparr/Reaparr/commit/796211884fc0994be4b436346fa6ab5ffa6c962a))
* **Web-UI:** Dispose scroll commands when the media table unmounts ([9d5e6fb](https://github.com/Reaparr/Reaparr/commit/9d5e6fbbb55c5d5c2b282c53ec036e910dab866e))
* **WebAPI:** Distinguish HTTP interruptions from storage failures ([c4a94a0](https://github.com/Reaparr/Reaparr/commit/c4a94a003eecc4f586851a73896043e77b425467))
* **WebAPI:** Distinguish partial library access refresh failures ([54a75e1](https://github.com/Reaparr/Reaparr/commit/54a75e120629f362954e073b182e2e61291a8198))
* **WebAPI:** Emit numeric IMDb identifiers in Torznab responses ([ee0ed94](https://github.com/Reaparr/Reaparr/commit/ee0ed94b87c02939be02830319b95f3031b6efc9))
* **Web-UI:** Enable keyboard directory navigation ([8c7e033](https://github.com/Reaparr/Reaparr/commit/8c7e033299c167307cb1eb39373818f9926ee558))
* **Web-UI:** Enforce dark-only application themes ([b7d9d95](https://github.com/Reaparr/Reaparr/commit/b7d9d9518605b0896e22fc5d65565718311bd4d9))
* **WebAPI:** Ensure fresh instance of BulkConfig for concurrent inserts ([8574cb3](https://github.com/Reaparr/Reaparr/commit/8574cb31b94bcf6ef0a285ec5eaf9077055a2ceb))
* **WebUI:** Ensure retired libraries are only offered when access overlaps the selected time window ([eb43438](https://github.com/Reaparr/Reaparr/commit/eb434380a4b27b192e7306ebb1f655fde44a1e16))
* ensure verify-release job runs before parallel uploads ([dc8233f](https://github.com/Reaparr/Reaparr/commit/dc8233fd0edbaf23cbc9b5b203bd1b45ffd99c90))
* **WebAPI:** Exclude disabled accounts from automatic token selection ([88a55f2](https://github.com/Reaparr/Reaparr/commit/88a55f24b724049edeb30b62b5763da78e451bc9))
* **WebAPI:** Exclude disabled libraries from sync recovery ([9920ef5](https://github.com/Reaparr/Reaparr/commit/9920ef5d98b454bf47dda9f4277afe00c28f4275))
* **Web-UI:** Exclude network headers and bodies from logging ([2bd8a00](https://github.com/Reaparr/Reaparr/commit/2bd8a0011f3a5d0bcc1c7c4015a33636013aeefd))
* **Web-UI:** Exclude notification credentials from session replay ([49a375d](https://github.com/Reaparr/Reaparr/commit/49a375d3b2a771e8873fda1da3b338f113b2e6f2))
* **WebAPI:** Expire historical download retry cooldowns ([530a02d](https://github.com/Reaparr/Reaparr/commit/530a02dd0776a64ad6821240ef920d1f202bacc0))
* **Web-UI:** Explain rejected credentials during token generation ([dd2e47a](https://github.com/Reaparr/Reaparr/commit/dd2e47a3618e0334c4528326d303b76158183312))
* **WebAPI:** Explain which assignment prevents folder deletion ([b813076](https://github.com/Reaparr/Reaparr/commit/b813076880d9487f4319a3e77efd0b4fa11d8e48))
* **WebAPI:** Explicitly project update notification wire fields ([2b55b05](https://github.com/Reaparr/Reaparr/commit/2b55b057c6b262ae70e08929ca5045ecef4ec56e))
* **Web-UI:** Expose error translations to the lint analyzer ([1701d25](https://github.com/Reaparr/Reaparr/commit/1701d250a895c1b464afb6e6b4d725ba01c17ef5))
* **WebAPI:** Fill missing episodes when queuing an existing show ([b62629b](https://github.com/Reaparr/Reaparr/commit/b62629b92fa5373adeb6132d3fe3b192a190a87e))
* **Web-UI:** Filter library choices by overlapping access intervals ([2fe1a76](https://github.com/Reaparr/Reaparr/commit/2fe1a76d6e1fb783585fb08237d8df74a1a24ff5))
* **Web-UI:** Filter ResizeObserver and Safari autofill noise from PostHog exceptions ([076fb1e](https://github.com/Reaparr/Reaparr/commit/076fb1e8a9b03c44340e232f0e0a4f957cb29569))
* **WebAPI:** Finish DASH stop after expected cancellation ([b8da336](https://github.com/Reaparr/Reaparr/commit/b8da3363a27b13231503272f526ccefbc36158b6)), closes [#18](https://github.com/Reaparr/Reaparr/issues/18)
* **WebAPI:** Fix background command and download memory retention ([#721](https://github.com/Reaparr/Reaparr/issues/721)) ([184b076](https://github.com/Reaparr/Reaparr/commit/184b07619ff660f672219abc2c8b41465113c483))
* **WebAPI:** Fixed timeout exceptions showing up as exceptions even when they are expected ([f4feb15](https://github.com/Reaparr/Reaparr/commit/f4feb15be45eb078c4d0069930a00ef0a460243a))
* **WebAPI:** Gate and parallelize InspectCode ([86ea7de](https://github.com/Reaparr/Reaparr/commit/86ea7de382220bfb9190f20e1a0b2fa0e31ccce9))
* **WebAPI:** Gate and parallelize InspectCode ([f1cbe85](https://github.com/Reaparr/Reaparr/commit/f1cbe850fc604f4c19909293641a063a61206903))
* **WebAPI:** Gate desktop initialization on instance ownership ([aab653a](https://github.com/Reaparr/Reaparr/commit/aab653a1c88baa27abd49d1b3154a895db50430d))
* **Web-UI:** Gate network notices on debug mode ([a4cae65](https://github.com/Reaparr/Reaparr/commit/a4cae6572cf3067884c0138b22c395ea885fbc7e))
* **Web-UI:** Generate desktop frontend assets with the desktop platform ([4519798](https://github.com/Reaparr/Reaparr/commit/451979830b8585f08ca563fdfb764e1ec06d1d37))
* **WebAPI:** Generate download notes only when publishing releases ([6b4c3da](https://github.com/Reaparr/Reaparr/commit/6b4c3da291dce602fee7548601c70c69f02821de)), closes [#601](https://github.com/Reaparr/Reaparr/issues/601)
* **WebAPI:** Generate lyrics streams in shared media fixtures ([6513b21](https://github.com/Reaparr/Reaparr/commit/6513b210f3f1943fa8a055cbf2460cd439472755))
* **Web-UI:** Guard background resize after renderer disposal ([f34c99e](https://github.com/Reaparr/Reaparr/commit/f34c99e78ef6620141584e982f20c3b6fc454a00))
* **Web-UI:** Handle confirm button keyboard activation ([4701417](https://github.com/Reaparr/Reaparr/commit/470141722cd33bd19b1af412601994e66164bf81))
* **Web-UI:** Handle directory navigation keyboard events ([8524cda](https://github.com/Reaparr/Reaparr/commit/8524cda57f98f7ffaa9e7ffb15279cdf3b5e70d1))
* **WebAPI:** Handle missing server access without thumbnail error floods ([42102db](https://github.com/Reaparr/Reaparr/commit/42102db1aa7e08a4c9b028db6dfa789c3a1e661d))
* **WebAPI:** Handle Plex thumbnail not found response ([6e9e447](https://github.com/Reaparr/Reaparr/commit/6e9e447eba076f78c81dc60368a0924490df5027))
* **WebAPI:** Handle Quartz completion races and continue pausing remaining downloads ([7e059f3](https://github.com/Reaparr/Reaparr/commit/7e059f369b0f67dafbcccbe5a124fe130bc586b2))
* **WebAPI:** Handle relaunch signals in browser-only desktop mode ([70a7b7d](https://github.com/Reaparr/Reaparr/commit/70a7b7dab20587a03ed6e70d08133d79834ef7ff))
* **WebAPI:** Harden authentication, image responses and release credentials ([#719](https://github.com/Reaparr/Reaparr/issues/719)) ([9429846](https://github.com/Reaparr/Reaparr/commit/942984600ea2b99023819a57275d3adee7123eef))
* **WebAPI:** Harden Docker startup guards and backup access errors ([4328237](https://github.com/Reaparr/Reaparr/commit/4328237d456268d64b1e3ff5e4ec190b7169a6a4))
* **WebAPI:** Harden Plex library retrieval and preserve caller diagnostics ([7fe1d64](https://github.com/Reaparr/Reaparr/commit/7fe1d64545141de0701af3412f9ee910e52dd417))
* **WebAPI:** Hide explicit media from disabled servers ([ef1be32](https://github.com/Reaparr/Reaparr/commit/ef1be32d66bddb2f9e2c056882d794244c3c41e5))
* **Web-UI:** Hide the loading bar during photo folder navigation ([758e275](https://github.com/Reaparr/Reaparr/commit/758e27505a9ba96fb0123554251c8467f386d008))
* **Web-UI:** Highlight available updates and show accurate release status ([bbac384](https://github.com/Reaparr/Reaparr/commit/bbac384c82159e821e01a9ad946b45c636181224)), closes [#743](https://github.com/Reaparr/Reaparr/issues/743)
* **Web-UI:** Honor confirmation for every requested TV type ([7d11a97](https://github.com/Reaparr/Reaparr/commit/7d11a976debfb443529544f293692c4bd41e2774))
* **WebAPI:** Honor GitHub update check rate limits ([1725f7b](https://github.com/Reaparr/Reaparr/commit/1725f7b4a65344e7da4bced2c783cdffd27ee926))
* **Web-UI:** Honor name masking in the account access report ([c15e357](https://github.com/Reaparr/Reaparr/commit/c15e3573b671497df3863ce45fec639a33718ae8))
* **Web-UI:** Ignore malformed comparison completion updates ([9a627ba](https://github.com/Reaparr/Reaparr/commit/9a627ba8055d386ffd4454d954313664e25e8a8e)), closes [#1](https://github.com/Reaparr/Reaparr/issues/1)
* **Web-UI:** Ignore negative metadata in server statistics ([0fdaaca](https://github.com/Reaparr/Reaparr/commit/0fdaaca349e602c28f3529c46280e10dfd17ba38))
* **Web-UI:** Ignore obsolete media overview requests ([6d539f9](https://github.com/Reaparr/Reaparr/commit/6d539f9d8730096c4782106e345daacd9cdaf4ce))
* **Web-UI:** Ignore superseded initialization status emissions ([558ce1c](https://github.com/Reaparr/Reaparr/commit/558ce1c65b2f34d6561627e7601093272937e9f8))
* **Web-UI:** Ignore superseded update check responses ([a5c3b3d](https://github.com/Reaparr/Reaparr/commit/a5c3b3d615dd776dfdc8957dc952410ab3cdb124))
* **Web-UI:** Improve mobile download rows ([dd9a7a4](https://github.com/Reaparr/Reaparr/commit/dd9a7a4330596989a4fa9faa6034ba6f6cf08f80)), closes [#735](https://github.com/Reaparr/Reaparr/issues/735)
* **WebAPI:** Improve project inspection logic in dev-test and desktop-validate workflows ([23f7c0e](https://github.com/Reaparr/Reaparr/commit/23f7c0ecf24f2f0e6d80c4e2d6f580dabe6a538c))
* **WebAPI:** Improve reliability, update handling and UI workflows ([#713](https://github.com/Reaparr/Reaparr/issues/713)) ([8659b1d](https://github.com/Reaparr/Reaparr/commit/8659b1deaaf9a1dac2526729a053ba3304136e2b))
* **Web-UI:** Include historical identities in access filters ([4b85104](https://github.com/Reaparr/Reaparr/commit/4b85104f6350558dff19bd0dccf9639101291ad0))
* **WebAPI:** Include stale libraries in active comparison checks ([fd4fe57](https://github.com/Reaparr/Reaparr/commit/fd4fe570b4f6ccc9535f018c38026efbbf159128))
* **Web-UI:** Include visible notification count in the bell label ([48112da](https://github.com/Reaparr/Reaparr/commit/48112da07e84d979a6702bce161d4f4c7b48908e))
* **WebAPI:** Inherit caller workflow permissions ([53c6f4c](https://github.com/Reaparr/Reaparr/commit/53c6f4c5fdde3cc2cc56b7c25e0208195c4b5e4b))
* **Web-UI:** Inherit library destinations during download confirmation ([ff10013](https://github.com/Reaparr/Reaparr/commit/ff10013bd17220d85d52a84dc7af913f41e6f654))
* **WebAPI:** Initialize integration test culture invariantly ([fe729c8](https://github.com/Reaparr/Reaparr/commit/fe729c871c35b1d42a1f395ae89956e26d1bcfa5))
* **WebAPI:** Initialize required subscription fields in unauthorized responses and test fixtures ([a9cbfb2](https://github.com/Reaparr/Reaparr/commit/a9cbfb2f8d204858ea10869dc6cf218e1a44402e))
* **WebAPI:** Invalidate comparison scopes for forced library syncs ([8cb8466](https://github.com/Reaparr/Reaparr/commit/8cb84662c7e56f8981dbc33e1eaf49ae17e6e015))
* **WebAPI:** Invalidate connection checks without blocking configuration saves ([d04a839](https://github.com/Reaparr/Reaparr/commit/d04a839d013023caea0cee35475f1f1a26502d02))
* **WebAPI:** Invalidate connection health when its URL changes ([e12ca51](https://github.com/Reaparr/Reaparr/commit/e12ca517bb44720dfa9d898d87acfc0c2279a6ec))
* **WebAPI:** Isolate library faker configuration between tests ([be391f7](https://github.com/Reaparr/Reaparr/commit/be391f762d9747dc2b69f7da91e964b1a4e34f7d))
* **WebAPI:** Isolate mixed-media progress log tracking ([e625ddb](https://github.com/Reaparr/Reaparr/commit/e625ddbd66e9898f3b50419bebb8379597cdf351))
* **Web-UI:** Keep account access histories separate ([8a03b30](https://github.com/Reaparr/Reaparr/commit/8a03b3008aafa012715142ab91afa3807a426c54))
* **WebAPI:** Keep adaptive Plex paging state local to each fetch ([e84d2b3](https://github.com/Reaparr/Reaparr/commit/e84d2b3ff225f3687d32ba4333a5a404c00e7984))
* **Web-UI:** Keep aggregate artist quality labels informational ([c5501d9](https://github.com/Reaparr/Reaparr/commit/c5501d9b7ddf44c26640dcc5fdea4cddd6d16c44))
* **WebAPI:** Keep authenticated thumbnails out of shared caches ([d401fb2](https://github.com/Reaparr/Reaparr/commit/d401fb2373490bfd824731907b8c67de7412a7be))
* **Web-UI:** Keep destination selection available after preview failure ([b50e132](https://github.com/Reaparr/Reaparr/commit/b50e132e4e7e9630f0a3acd1823968ee24b920b6))
* **Web-UI:** Keep detailed server statistics readable ([9a33053](https://github.com/Reaparr/Reaparr/commit/9a33053704f6f305d8c5580b676a2e8713ab2931))
* **WebAPI:** Keep direct download probe timeouts retryable ([981fb28](https://github.com/Reaparr/Reaparr/commit/981fb28dad716dfee8eb66ad52892173ca726083))
* **WebAPI:** Keep direct Plex authentication failures out of automatic retries ([c79ca6a](https://github.com/Reaparr/Reaparr/commit/c79ca6adbd53449fabffae7718b538d1da6145f7))
* **Web-UI:** Keep download details scoped to each dialog opening ([6f2b238](https://github.com/Reaparr/Reaparr/commit/6f2b238544a76931d991e13de2b285261f82acdb))
* **WebAPI:** Keep download journey logs in lifecycle order ([ad65c8f](https://github.com/Reaparr/Reaparr/commit/ad65c8fbebd70759ab378291b2a3a041096c4d0a))
* **WebAPI:** Keep download queue alive after individual check failures ([e9695fa](https://github.com/Reaparr/Reaparr/commit/e9695faf03e8a82fb965b6364707299aa776e50e))
* **Web-UI:** Keep failed notification actions retryable ([ab51c87](https://github.com/Reaparr/Reaparr/commit/ab51c87d9974c1144aa3c357e505879eeec2f2fb))
* **WebAPI:** Keep folder paths available when drives are missing ([3f5b8de](https://github.com/Reaparr/Reaparr/commit/3f5b8de0a88e6efc352136ef29c731dd6cd2e24b))
* **Web-UI:** Keep full media refreshes alive across reconnects ([48559fb](https://github.com/Reaparr/Reaparr/commit/48559fb8c6376dfe7f2af3a08e54ad9679579838))
* **WebAPI:** Keep inaccessible sync jobs dormant and resume them when access returns ([915b4d5](https://github.com/Reaparr/Reaparr/commit/915b4d5e5c682d87199e10ca91c0c35b24555a60))
* **Web-UI:** Keep mobile poster menus measurable in Firefox ([6ce4118](https://github.com/Reaparr/Reaparr/commit/6ce4118c42aa3551a40bfe23c94c8339478726d0))
* **WebAPI:** Keep ownership updates valid for non-comparable libraries ([4233a8c](https://github.com/Reaparr/Reaparr/commit/4233a8ce8ee419b2c2b5c7d1942f91a952dd2314))
* **WebAPI:** Keep partial Plex library results when pagination stops early ([6f0858e](https://github.com/Reaparr/Reaparr/commit/6f0858e125a16bd1aeb415668fb3cf5604767b98))
* **Web-UI:** Keep queued cancel action aligned right ([f738a4b](https://github.com/Reaparr/Reaparr/commit/f738a4b643bd28c8291df643fc56bcdd11481939))
* **Web-UI:** Keep release selection and credential save status accurate after refresh ([073992e](https://github.com/Reaparr/Reaparr/commit/073992ef8b5d50f6bff7c666a1e1528a06120f57))
* **WebAPI:** Keep routing after a notification fails ([a5b99a3](https://github.com/Reaparr/Reaparr/commit/a5b99a329481cadd24804857831f9dc6e1125345))
* **Web-UI:** Keep server dialogs open when disabling fails ([c47044c](https://github.com/Reaparr/Reaparr/commit/c47044cb5b6f44a9ceae3708d5afabb655c9650c))
* **WebAPI:** Keep the Git revision out of the informational version ([16e86b1](https://github.com/Reaparr/Reaparr/commit/16e86b1833f6cc1d4605fd90a1495f6903c39679))
* **WebAPI:** Keep unfinished episodes when clearing completed downloads ([197d13e](https://github.com/Reaparr/Reaparr/commit/197d13eeec1d206c169b8d0e01897d43bc5a9568))
* **Web-UI:** Keep viewport test resize handlers synchronous ([da6653d](https://github.com/Reaparr/Reaparr/commit/da6653d92b959a952b3f2367433f9b23d413a5c1))
* **WebAPI:** Launch the packaged Linux AppImage when requested ([ea05f64](https://github.com/Reaparr/Reaparr/commit/ea05f64dbbdac072efa6abe7f09cd108ddb10843))
* **Web-UI:** Leave automatic movie and episode version selection to the server ([1d24d22](https://github.com/Reaparr/Reaparr/commit/1d24d22f6ba9a012c18564e0f1c1d7d73161b321))
* **WebAPI:** Limit move retries and require manual restart ([8ebf23b](https://github.com/Reaparr/Reaparr/commit/8ebf23b5e3d6276196067f58774f6a7c7b1ccb61)), closes [#8](https://github.com/Reaparr/Reaparr/issues/8)
* **WebAPI:** Limit pipeline deadline to test jobs ([272d8dc](https://github.com/Reaparr/Reaparr/commit/272d8dccf0e2feaf2175e2048c74d79ce57aa5ef))
* **WebAPI:** Limit publishing credentials to semantic release steps ([bed0c75](https://github.com/Reaparr/Reaparr/commit/bed0c754d3005ffad977e5cdcba41545fdd65f6e))
* **Web-UI:** Limit TV comparison downloads to selected episodes ([850bd0e](https://github.com/Reaparr/Reaparr/commit/850bd0e85e60120483216609f510c2394a60c68a))
* **Web-UI:** Localize the comparison-state sort option ([fe02ec6](https://github.com/Reaparr/Reaparr/commit/fe02ec698a33a2d4c005f59bba9a0f8765ff31a6))
* **Web-UI:** Lock credential fields during load and save ([4566b5d](https://github.com/Reaparr/Reaparr/commit/4566b5d224a8fc2e517913fcb24853dd26d3c3ab))
* **WebAPI:** Log folder capacity lookup failures ([086f43e](https://github.com/Reaparr/Reaparr/commit/086f43edde4740c24b76d671db4044a3805d3856))
* **WebAPI:** Log notification delivery failures at verbose level ([1174862](https://github.com/Reaparr/Reaparr/commit/11748625da8efdd3f853154a2ec25d82932f19f4))
* **WebAPI:** Log SignalR client heartbeat timeouts at debug level ([075cc21](https://github.com/Reaparr/Reaparr/commit/075cc2183309547c3c4f366f4f9b6ea6f2255789))
* **WebAPI:** Log successful header authentication at verbose level ([17f7a0b](https://github.com/Reaparr/Reaparr/commit/17f7a0b93075c63e27516a8192271c242b919c0d))
* **WebAPI:** Log truthful desktop dry-run plans ([e0910a4](https://github.com/Reaparr/Reaparr/commit/e0910a4469d71d6e153b79fcc455b3f561a27f31))
* **WebAPI:** Log truthful desktop dry-run plans ([9001165](https://github.com/Reaparr/Reaparr/commit/900116519a1d2f78305e3d0df1582f1bb0030110))
* **WebAPI:** Log unexpected exceptions returned from library refresh commands ([5265f7e](https://github.com/Reaparr/Reaparr/commit/5265f7ecb396a02a6aa36bc59c7a4bf6a8545502))
* **WebAPI:** Make download previews independent of existing tasks ([1ca655a](https://github.com/Reaparr/Reaparr/commit/1ca655a6983b98c7504a0a6328ecdd220ec005ef))
* **WebAPI:** Make library sync queue admission atomic ([af099f3](https://github.com/Reaparr/Reaparr/commit/af099f3ad5823054c4752dcf8fefc2afed7031b6))
* **WebAPI:** Mark unmatched empty remote shows as missing ([2f7df6f](https://github.com/Reaparr/Reaparr/commit/2f7df6f646ac05448991588c2527fd1dbcd3b5c9)), closes [#12](https://github.com/Reaparr/Reaparr/issues/12)
* **WebAPI:** Mask account display names in credential validation logs ([13ba1fc](https://github.com/Reaparr/Reaparr/commit/13ba1fc0112fd55b61ef50a10ba504f792412972))
* **Web-UI:** Mask library names in disabled library warnings ([47e7a1c](https://github.com/Reaparr/Reaparr/commit/47e7a1cb87a7631e0a9bdbe25c9899f708e55a1d))
* **Web-UI:** Mask library names in server settings ([1c02c21](https://github.com/Reaparr/Reaparr/commit/1c02c21598f94b1b082759587b3e6a45e0cf6ced))
* **WebAPI:** Mask Plex authentication token request fields ([772e79c](https://github.com/Reaparr/Reaparr/commit/772e79c093d6b6cafe067e871d23a3e9e20a2800))
* **WebAPI:** Match daily episode searches by air date ([7eb19b2](https://github.com/Reaparr/Reaparr/commit/7eb19b22d22d79ba57b6a422be0a9064ede1e820))
* **WebAPI:** Match daily episode searches by air date ([011ce32](https://github.com/Reaparr/Reaparr/commit/011ce32b9be9eee01f89d5c1fa4c65b5f3928c25))
* **WebAPI:** Match daily episode searches by air date ([2fb1ad6](https://github.com/Reaparr/Reaparr/commit/2fb1ad648d805cfe281040a18e7bfdd68651e810))
* **Web-UI:** Match equivalent language identifiers in media filter selections ([b6a476b](https://github.com/Reaparr/Reaparr/commit/b6a476b5b76df7ca30bf8602d6fa697d23b8b292))
* **WebAPI:** Match regional language tags consistently in filters and metadata ([0180b64](https://github.com/Reaparr/Reaparr/commit/0180b64b2d24354272235e5abb298d5392e50ec0))
* **WebAPI:** Match TV children by Plex parent rating keys ([aeccd51](https://github.com/Reaparr/Reaparr/commit/aeccd51a92fb258adef5dfec421918386cd82702))
* **WebAPI:** Match TV download previews to the selected episode parts ([7ce799b](https://github.com/Reaparr/Reaparr/commit/7ce799be454f953f4f421c712174414058bc74d2))
* **Web-UI:** Merge overlapping download log reads by ID ([4d49c42](https://github.com/Reaparr/Reaparr/commit/4d49c4233bc7d3c3eb1fdc5ff41d99458f501801))
* **WebAPI:** Move connection status persistence to callers ([b0ff30d](https://github.com/Reaparr/Reaparr/commit/b0ff30d1d27753907e96690d7c15bca516c6551e))
* **Web-UI:** Name the download log toolbar controls ([8ee8afd](https://github.com/Reaparr/Reaparr/commit/8ee8afd3d7dc8f83906e71f26ab7cd8836273067))
* **WebAPI:** Normalize media search queries consistently ([47736bb](https://github.com/Reaparr/Reaparr/commit/47736bb891c33b022aaa03fd98e16fb133400fed))
* **WebAPI:** Notify only after the download completion write wins ([ffe2fde](https://github.com/Reaparr/Reaparr/commit/ffe2fdebe5d5bee1a752992dc55267568001111c))
* **WebAPI:** Omit absent SDK union fields from mock Plex responses ([4c8f667](https://github.com/Reaparr/Reaparr/commit/4c8f66752e5befe48b3d10a55b4a99ec4903f81c))
* **Web-UI:** Open movie details from table titles ([bd33696](https://github.com/Reaparr/Reaparr/commit/bd336960e5e6d2c449e084f63e55231a4cf2d98e))
* **WebAPI:** Open the development UI in browser-only desktop mode ([423b482](https://github.com/Reaparr/Reaparr/commit/423b482109f4ab3f080402202e43e791d0d7a27d))
* **WebAPI:** Order download snapshots with patch publication ([67934d2](https://github.com/Reaparr/Reaparr/commit/67934d26d80d120d8a45533793527b5af1a80981))
* **WebAPI:** Pause queued sibling downloads before stopping active jobs ([fc329d5](https://github.com/Reaparr/Reaparr/commit/fc329d58c455bbe2ce33732e403d9a9cc428890f))
* **WebAPI:** Persist buffered progress before download finishes ([951c22a](https://github.com/Reaparr/Reaparr/commit/951c22a2e4c75363de2f7feb22107425fcc473b4))
* **WebAPI:** Persist exact DASH output size before completion ([49b0af6](https://github.com/Reaparr/Reaparr/commit/49b0af6284d76b8a37c5e26d957ee2a21916e12c)), closes [#7](https://github.com/Reaparr/Reaparr/issues/7)
* **WebAPI:** Persist the submitted disclaimer choice ([046b329](https://github.com/Reaparr/Reaparr/commit/046b329453e35719175e091193700c07bfa17943))
* **WebAPI:** Pin Chrome across parallel Cypress workers ([735f671](https://github.com/Reaparr/Reaparr/commit/735f671751955ad24698bc29a9558d30e7d4fc75))
* **Web-UI:** Place inaccessible banner above media ([2b7482d](https://github.com/Reaparr/Reaparr/commit/2b7482d658e980fe4e32c1e28c9b9a4247ff3ad5))
* **Web-UI:** Preserve account dialog ownership during saves ([3b7502e](https://github.com/Reaparr/Reaparr/commit/3b7502eb74abc3bb26aa973893a727a7f3c452c0))
* **Web-UI:** Preserve account drafts when saving fails ([7f0c362](https://github.com/Reaparr/Reaparr/commit/7f0c362a442d7cbb8a96d45d0e9a4b9aeeeabef5))
* **WebAPI:** Preserve account refresh failures in results ([f561bf8](https://github.com/Reaparr/Reaparr/commit/f561bf8b95f90cb68c6ed16add97a4c7e502eb19))
* **WebAPI:** Preserve assigned and default folder roles ([9c133e7](https://github.com/Reaparr/Reaparr/commit/9c133e7477e2858798a016ab7fdda6df348bc57d))
* **WebAPI:** Preserve authoritative update check failures ([6ae2890](https://github.com/Reaparr/Reaparr/commit/6ae289040bca3370728b6fb007c62faa1ae106b0))
* **WebAPI:** Preserve buffered progress during flush failures ([90efec3](https://github.com/Reaparr/Reaparr/commit/90efec30c6d06990acd6af855f7e4d9d02b93de9))
* **WebAPI:** Preserve caller permissions in desktop workflow ([c82746e](https://github.com/Reaparr/Reaparr/commit/c82746e78b1a14691de5274f9a0400bc32a6e611))
* **WebAPI:** Preserve cancellations during automatic library sync admission ([8d84f47](https://github.com/Reaparr/Reaparr/commit/8d84f473ca0d377fcc988315d6a6d54cedb4f168))
* **WebAPI:** Preserve case-insensitive IMDb comparison candidates ([b36031b](https://github.com/Reaparr/Reaparr/commit/b36031b633c36c0dd988189abfc3083de7a8c02f))
* **WebAPI:** Preserve committed move outcomes ([7d081bf](https://github.com/Reaparr/Reaparr/commit/7d081bf669e2a1cdcbbbbab77d9fb62f2c2f5177))
* **WebAPI:** Preserve comparison records when scheduler deletion fails ([e03edb1](https://github.com/Reaparr/Reaparr/commit/e03edb1b430a74ef186f609676cb89b959de42df))
* **WebAPI:** Preserve comparisons when job cancellation fails ([f53f4b6](https://github.com/Reaparr/Reaparr/commit/f53f4b672c0cd530207861011ac723d68274f69f))
* **WebAPI:** Preserve completed moves during late download pauses ([b29bbd1](https://github.com/Reaparr/Reaparr/commit/b29bbd1e696068ec79e2286ceb01faac902d9ece))
* **Web-UI:** Preserve connection check activity without server IDs ([f9d53d9](https://github.com/Reaparr/Reaparr/commit/f9d53d98e16dd61236fa5166f089149798d68b24))
* **WebAPI:** Preserve current comparison state in media details ([fd30330](https://github.com/Reaparr/Reaparr/commit/fd303307ce70594190d1a35c465f0d01a30d6051))
* **WebAPI:** Preserve custom connection ownership during refresh ([9b06517](https://github.com/Reaparr/Reaparr/commit/9b06517eddd0986f29cdd44a2139e74436f8392b))
* **WebAPI:** Preserve DASH cancellation result ([4fff125](https://github.com/Reaparr/Reaparr/commit/4fff1257060e037c1a5d511bfb7ce6edf4a1cc3c))
* **WebAPI:** Preserve deletion notifications and pause progress ordering ([80d0a2b](https://github.com/Reaparr/Reaparr/commit/80d0a2bd7275342fdfe00873754f1afff58b2844))
* **WebAPI:** Preserve desktop restore control during publish ([6703e6f](https://github.com/Reaparr/Reaparr/commit/6703e6fc959e281df9e4b8c0fa5f7714f8cd52bd))
* **WebAPI:** Preserve download job compatibility after rebase ([7635609](https://github.com/Reaparr/Reaparr/commit/76356092cff4192e394c1053798668e75e96d168))
* **WebAPI:** Preserve durable progress when resuming paused moves ([1fa84a6](https://github.com/Reaparr/Reaparr/commit/1fa84a69a0b6f828713f85abffc3d0fd3cfb16a7))
* **WebAPI:** Preserve explicit season zero in Torznab searches ([6dd43e7](https://github.com/Reaparr/Reaparr/commit/6dd43e75503b0c26474622f2cdc4ed7a952a3a9b))
* **Web-UI:** Preserve failed credential saves and editable drafts ([3c8c2ab](https://github.com/Reaparr/Reaparr/commit/3c8c2ab0ebd88f8ab4b9bbfcc31b75472e3fddf5))
* **Web-UI:** Preserve failed download action results ([867fe25](https://github.com/Reaparr/Reaparr/commit/867fe25d4305b27e7cd16bbd5384ef96e2b82a8f))
* **Web-UI:** Preserve failed folder writes and dialog recovery ([ba02bbf](https://github.com/Reaparr/Reaparr/commit/ba02bbfcc713d0c39541b3aa03dbb6e473b35a3a))
* **Web-UI:** Preserve generic dialog payload typing ([b5a54db](https://github.com/Reaparr/Reaparr/commit/b5a54db545341288371c3cd05c29f832b939544b))
* **WebAPI:** Preserve handled download job outcomes ([aa75efc](https://github.com/Reaparr/Reaparr/commit/aa75efc7d817433d6534a04fcd574a46ea897396))
* **WebAPI:** Preserve identity and persistence in login cookies ([2402445](https://github.com/Reaparr/Reaparr/commit/2402445c2d12a4a61460ad475663701b716c7a58))
* **Web-UI:** Preserve legacy descending title routes ([313026d](https://github.com/Reaparr/Reaparr/commit/313026de04ba44aa94d62e78c1a5c9767876e4a7))
* **Web-UI:** Preserve library scope in bulk downloads ([74a7b12](https://github.com/Reaparr/Reaparr/commit/74a7b12998cc8d318e9728853f330a25166044c1))
* **WebAPI:** Preserve local media when Plex returns incomplete library pages ([acc1c78](https://github.com/Reaparr/Reaparr/commit/acc1c782b7d0e36c7d00e98474fd824b562912a9))
* **Web-UI:** Preserve log exports across tabs and stabilize race tests ([453cfbc](https://github.com/Reaparr/Reaparr/commit/453cfbc3cff1fa855d644dfb28e164a11f2dc3b2))
* **WebAPI:** Preserve logger lifecycle and existing sinks ([6906137](https://github.com/Reaparr/Reaparr/commit/690613751a644e0d30125cc9be3e78ead50006b4))
* **WebAPI:** Preserve music refresh cancellation without false errors ([9dd9b35](https://github.com/Reaparr/Reaparr/commit/9dd9b35990cebd71b8f10f9cd64497868220364a))
* **Web-UI:** Preserve notification recovery and directory focus ([6304543](https://github.com/Reaparr/Reaparr/commit/630454309dea39c700aea816bf758061c41b23c5))
* **WebAPI:** Preserve notification serialization without positional warnings ([86e4274](https://github.com/Reaparr/Reaparr/commit/86e4274849302281b3082028e895d4096f9b928f))
* **Web-UI:** Preserve only acknowledged writes across concurrent settings reads ([33080c5](https://github.com/Reaparr/Reaparr/commit/33080c57d77607f662244afda97908f96df30f38))
* **WebAPI:** Preserve original filenames when DASH copies both video and audio ([dde0f1a](https://github.com/Reaparr/Reaparr/commit/dde0f1ad4607e96b75a9ccbb9911b0ad38006ac6))
* **Web-UI:** Preserve overview metadata when searches replace initialization ([e63d088](https://github.com/Reaparr/Reaparr/commit/e63d088aec242474879ac953a5c0baf46ee1490e))
* **Web-UI:** Preserve pending photo navigation during resize ([b10d0f2](https://github.com/Reaparr/Reaparr/commit/b10d0f2b54fd7554ff1016c2d49a632b5aa24b74))
* **Web-UI:** Preserve pending settings and reload media when reconnect changes the query ([3ff4dec](https://github.com/Reaparr/Reaparr/commit/3ff4dec9027d8e6eecf3c709537436d9316d94a1))
* **WebAPI:** Preserve per-track music download placement ([df93325](https://github.com/Reaparr/Reaparr/commit/df933257a62b7a4c569560c987928f5e0cbba437))
* **WebAPI:** Preserve persisted root membership in empty media selections ([afa13cf](https://github.com/Reaparr/Reaparr/commit/afa13cf1c5c70b0fcb723c6a50246cd71a179edc))
* **Web-UI:** Preserve photo inspector membership pages ([c509a0b](https://github.com/Reaparr/Reaparr/commit/c509a0bd28ee2b8138842d214836ccb5f50b3be0))
* **WebAPI:** Preserve progress when direct downloads are interrupted ([5bf46a2](https://github.com/Reaparr/Reaparr/commit/5bf46a22b88f3543b8af32069fb25fdd8e35c1a2))
* **WebAPI:** Preserve quality sorting after video quality rename ([d9bbd5e](https://github.com/Reaparr/Reaparr/commit/d9bbd5e05a47000885d46f35735dd41c755ad9b2))
* **WebAPI:** Preserve queue admission ownership ([03f929f](https://github.com/Reaparr/Reaparr/commit/03f929f2756b76ddc9f4d6026e5aa2aacb29b8e0))
* **WebAPI:** Preserve resolution labels in comparison navigation ([19bb118](https://github.com/Reaparr/Reaparr/commit/19bb118155a310e71f7bbab13eb35d38870a55f6))
* **WebAPI:** Preserve selected TV episode downloads ([ae64886](https://github.com/Reaparr/Reaparr/commit/ae648860bdc059b935ba83f1adccff0952fde3d6))
* **Web-UI:** Preserve server access before library discovery ([0cfae85](https://github.com/Reaparr/Reaparr/commit/0cfae85fbc23c4c24fc9ea8be8887c686baf9c52))
* **WebAPI:** Preserve settings during overlapping updates ([d7139e9](https://github.com/Reaparr/Reaparr/commit/d7139e9d2b55fa4011a3157c939315b04c93f28b))
* **WebAPI:** Preserve settings module subscriptions after reset ([1f18da8](https://github.com/Reaparr/Reaparr/commit/1f18da8629259e90ef8e392e7477d5ad856b854f))
* **WebAPI:** Preserve shared photo files and recover partial deletions ([deb91dc](https://github.com/Reaparr/Reaparr/commit/deb91dcc0e13fabcc2274e99d5d482a7ddea31d2))
* **WebAPI:** Preserve stored comparisons and detect TV quality upgrades ([e10fd84](https://github.com/Reaparr/Reaparr/commit/e10fd842ab7549f98d97165ccd9ffaf60e591eb6))
* **Web-UI:** Preserve successful account deletion across refresh failures ([d65562f](https://github.com/Reaparr/Reaparr/commit/d65562fc47c72a6d98c10586477f83a910752ee8))
* **WebAPI:** Preserve text-only exception stacks in PostHog events ([4d4fbda](https://github.com/Reaparr/Reaparr/commit/4d4fbda335553a8c649b9f5397855a84e4ff1e50))
* **Web-UI:** Preserve the active media overview when disabling a library ([17f48ec](https://github.com/Reaparr/Reaparr/commit/17f48ec75ff82df2169eca9bacbff8072b14d241))
* **WebAPI:** Preserve the desktop SDK root during Velopack setup ([3f9a885](https://github.com/Reaparr/Reaparr/commit/3f9a885640a11915d0bf7b0baf7bb4e2d0fa049b))
* **Web-UI:** Preserve the session when logout fails ([8f9228b](https://github.com/Reaparr/Reaparr/commit/8f9228b4ec35a2952203899f14e1e29df35e4e81))
* **Web-UI:** Preserve token generation failures and recovery ([b9c08a9](https://github.com/Reaparr/Reaparr/commit/b9c08a985ae06b05b1d69ed1d54a91fb856baa04))
* **WebAPI:** Preserve TV download placement per selection ([291098b](https://github.com/Reaparr/Reaparr/commit/291098b5f1668f3c297b827285e269f343e2115d))
* **Web-UI:** Preserve unrelated library queue snapshot updates ([03e03aa](https://github.com/Reaparr/Reaparr/commit/03e03aa0fd49a73573a17343a955d1b7fb7c8de5))
* **Web-UI:** Preserve Vue setup initialization order ([b4d6435](https://github.com/Reaparr/Reaparr/commit/b4d643578ecdd6c4d132cd5b78f60aa4d78331c4))
* **WebAPI:** Prevent download ETA overflow ([4373275](https://github.com/Reaparr/Reaparr/commit/4373275fcb8c9f6a1235e539f276c0582a02b87e))
* **Web-UI:** Prevent header resize observer feedback ([6536c2b](https://github.com/Reaparr/Reaparr/commit/6536c2b3623c3f93620a70a9e6d94a77e2450085))
* **WebAPI:** Prevent log message fields from overwriting caller metadata ([0b52577](https://github.com/Reaparr/Reaparr/commit/0b52577abd0fba0523fdbbe40776729dd7bb46cc))
* **data:** prevent music comparison inspection stalls ([7374c38](https://github.com/Reaparr/Reaparr/commit/7374c3817c38e62b20a83efa800d96452b09dc68))
* **Web-UI:** Prevent overlapping edits to the same folder ([cb281da](https://github.com/Reaparr/Reaparr/commit/cb281da06e03a875311381d2823ba50cbb55f778))
* **Web-UI:** Prevent overlapping login attempts ([879eff2](https://github.com/Reaparr/Reaparr/commit/879eff2e636cd87bde17c14a6571bac6cbddce0d))
* **WebAPI:** Prevent Qodana from analyzing generated files ([c5d0b7d](https://github.com/Reaparr/Reaparr/commit/c5d0b7d3dc7cce4a20c0869ed4f986001db7a3f8))
* **Web-UI:** Prevent server statistics text wrapping ([6efbd2c](https://github.com/Reaparr/Reaparr/commit/6efbd2cbf90663c7009f22d3620d301d787e575a))
* **Web-UI:** Prevent stale library sync snapshots from overwriting state ([cb72ef6](https://github.com/Reaparr/Reaparr/commit/cb72ef6f83ef78fd36a601a1ffff06c0ece2d9e8))
* **WebAPI:** Prevent sync execution for disabled servers ([f1228e9](https://github.com/Reaparr/Reaparr/commit/f1228e983da30eb114c277e5bf72e380e61f2993))
* **Web-UI:** Prevent virtualizer crash during unmount ([6b647c0](https://github.com/Reaparr/Reaparr/commit/6b647c0976751085ee1a8a86bcefaf0e37b3c798))
* **WebAPI:** Prevent waiting rebuilds from blocking library syncs ([a601406](https://github.com/Reaparr/Reaparr/commit/a601406cf06d4bc31f846ad279b56182f784d987))
* **WebAPI:** Preview only the movie version and parts that will be queued ([5edeb50](https://github.com/Reaparr/Reaparr/commit/5edeb504a1e10bfe77637bb78dd8a6b93a069bec))
* **WebAPI:** Propagate download scheduling failures before cooldown ([2e0e37e](https://github.com/Reaparr/Reaparr/commit/2e0e37e4f90405d3d7378cf4b1fc85634152d8ea))
* **WebAPI:** Propagate settings recovery failures without silent parse defaults ([d1f92de](https://github.com/Reaparr/Reaparr/commit/d1f92de4cdd5171d02c2165eccfd680e7a2a5831))
* **WebAPI:** Protect frontend inputs during desktop publish ([2d723ea](https://github.com/Reaparr/Reaparr/commit/2d723ea134963cc7fcaef7885b04b6a487cdc871))
* **WebAPI:** Protect managed connection ownership and deletion ([a6c1534](https://github.com/Reaparr/Reaparr/commit/a6c1534d447da273635ce3a463d329a307a8143a))
* **Web-UI:** Provide plexLibraryId in MediaPoster access test fixture ([74138a9](https://github.com/Reaparr/Reaparr/commit/74138a9961f2189b2c351685c0761c19c1cd5dfd))
* **WebAPI:** Publish committed Plex connectivity transitions in order ([d0a6688](https://github.com/Reaparr/Reaparr/commit/d0a66883da7e712899d67109f95be27216450cae))
* **WebAPI:** Queue every part of multipart TV episodes ([69c1d6e](https://github.com/Reaparr/Reaparr/commit/69c1d6e895b600b5d2e091aad37d09094879c8de))
* **WebAPI:** Read all GitHub release pages ([e417a53](https://github.com/Reaparr/Reaparr/commit/e417a53c21f0668efdbac206c555c487dcc1c734))
* **WebAPI:** Read complete desktop relaunch signals ([c513674](https://github.com/Reaparr/Reaparr/commit/c5136745924a160d4731f815f63f5e479fc5116f))
* **WebAPI:** Read watchdog attempt from the runner environment ([da83413](https://github.com/Reaparr/Reaparr/commit/da834131f0277e4bdb18d47b33d9a3542289cc4d))
* **Web-UI:** Rebind persistent dialogs when the session resets ([3e024ad](https://github.com/Reaparr/Reaparr/commit/3e024ada38b6cdae376557e8d656455329b31d6b))
* **WebAPI:** Recalculate scheduled shares after cap changes ([ae2d9c2](https://github.com/Reaparr/Reaparr/commit/ae2d9c29aadf5b8ae32a418712b004ffc366fc03))
* **WebAPI:** Recheck connections within status persistence transaction ([20fbd75](https://github.com/Reaparr/Reaparr/commit/20fbd75c47f15856978e5db40384758cb1531861))
* **WebAPI:** Recheck running jobs after Quartz trigger lookup ([691ba97](https://github.com/Reaparr/Reaparr/commit/691ba97e8534dd3ec6e35b197c3363a6e502d814))
* **WebAPI:** Reconcile confirmed empty television libraries ([3748c5d](https://github.com/Reaparr/Reaparr/commit/3748c5d151df39b8c03ea1ff6881392e51990560))
* **Web-UI:** Reconcile downloads after reconnecting ([a1fd301](https://github.com/Reaparr/Reaparr/commit/a1fd3010e0b593811c9cbaffc80cc514a4f50df3))
* **WebAPI:** Reconcile ready-to-move downloads during startup ([da26a18](https://github.com/Reaparr/Reaparr/commit/da26a1871635c1be1646507511cf67950307cc16))
* **WebAPI:** Reconcile removed connections during server health checks ([617d4d0](https://github.com/Reaparr/Reaparr/commit/617d4d07b957990c1bd3cbd88eb2dedb0beb3d16))
* **WebAPI:** Record library access loss confirmed by both server inventories ([d04db14](https://github.com/Reaparr/Reaparr/commit/d04db1487a742a1d2ee2b33ed6ea01e1ace745c4))
* **WebAPI:** Recover from duplicate Plex rating keys ([6d2ea9a](https://github.com/Reaparr/Reaparr/commit/6d2ea9a85b05c5addea3bd0f3e03b549bacb47d7))
* **Web-UI:** Recover from stale lazy imports once per build ([34180fb](https://github.com/Reaparr/Reaparr/commit/34180fb115e0c5bb4927cfb9f294b59bc5e56f79))
* **WebAPI:** Recover interrupted download restarts safely ([3c1b8e3](https://github.com/Reaparr/Reaparr/commit/3c1b8e30a2d068c7a4bcec02e747a83274f3319f))
* **WebAPI:** Recover interrupted library syncs and persist cancellation ([e41f52e](https://github.com/Reaparr/Reaparr/commit/e41f52e8a630e2b3e9bc1abe9d5e8d3e51904fe9))
* **Web-UI:** Recover missed library completions and server inspections after reconnect ([9d2dba8](https://github.com/Reaparr/Reaparr/commit/9d2dba84df9e15a85fc4b0445580ed4b4292c350))
* **WebAPI:** Recover missing lyrics languages during incremental music sync ([af8f856](https://github.com/Reaparr/Reaparr/commit/af8f856231d492b1c7656108e79d5917f5aa3fe3))
* **WebAPI:** Recover missing Plex audio identifiers using shared language mappings ([d4a7e84](https://github.com/Reaparr/Reaparr/commit/d4a7e84dd7580fee549bef4f0ab6a6a3d508cd2f))
* **Web-UI:** Recover music Back navigation from invalid library IDs ([fe362d7](https://github.com/Reaparr/Reaparr/commit/fe362d70eec6bf56f6d0f506e2febe9336b68dbf))
* **WebAPI:** Recover music comparisons after interrupted invalidation ([e50ae6c](https://github.com/Reaparr/Reaparr/commit/e50ae6c67220c2badf90e7af60c7b4c3e263e5ad))
* **WebAPI:** Recover replaced music tracks on restart and weight download progress by bytes ([6f114fa](https://github.com/Reaparr/Reaparr/commit/6f114fab9b578f63c88b7e064b6462ffe43283be))
* **Web-UI:** Redact hash-route credentials and exercise masking probe ([c5d2f50](https://github.com/Reaparr/Reaparr/commit/c5d2f50b3425b8846668ed0eb5aef67a7bc8ba70))
* **WebAPI:** Reduce Plex library page size on timeout retries ([8cbe393](https://github.com/Reaparr/Reaparr/commit/8cbe393a02e06a769270b8276de8e4daae7bafa5))
* **WebAPI:** Reduce Plex stream page size after timeouts ([45b7352](https://github.com/Reaparr/Reaparr/commit/45b735282407f9cb70318423f43058e16be4ebec))
* **WebAPI:** Refresh download clients after bulk clearing ([b4f184b](https://github.com/Reaparr/Reaparr/commit/b4f184b22a2d622b83200a0be64f50c6ebdfb7ca))
* **WebAPI:** Refresh downloads after committed replacements even when restart fails ([9ec818b](https://github.com/Reaparr/Reaparr/commit/9ec818bdb61a6ad5870312c5add40ccf42785096))
* **Web-UI:** Refresh downloads once per notification ([34260ea](https://github.com/Reaparr/Reaparr/commit/34260eaf3f9138a8d40d0f8f96c67397883e5f3e))
* **WebAPI:** Refresh library totals for unchanged snapshots ([d872196](https://github.com/Reaparr/Reaparr/commit/d872196608e006903b3f4223493733b84a6197a5))
* **Web-UI:** Refresh media from successful comparison completion events ([3f7ba26](https://github.com/Reaparr/Reaparr/commit/3f7ba26f94dbc8959392e6cc8d3f71e5f8fdb1aa))
* **Web-UI:** Refresh mounted posters when artwork changes ([44ac771](https://github.com/Reaparr/Reaparr/commit/44ac771913a1f1b708cc6e825f30a321cd651237))
* **Web-UI:** Refresh sync queue state from authoritative snapshots ([13171e2](https://github.com/Reaparr/Reaparr/commit/13171e24198069fc00ea9526d9cc46f404eee807))
* **WebAPI:** Register command validators in shared application startup ([587729f](https://github.com/Reaparr/Reaparr/commit/587729f4a04f8e7e87e7811f2e02c6837867dd87))
* **Web-UI:** Register i18n plugin in MediaTypeIconsDebug unit test ([287b1d9](https://github.com/Reaparr/Reaparr/commit/287b1d9f8a4ee6df94dfbd61f3edda24db354e25))
* **WebAPI:** Reject ambiguous packaged AppImage launches ([228c1fd](https://github.com/Reaparr/Reaparr/commit/228c1fdf6f081b3b262d5cd80bf0c46851cef4d7))
* **WebAPI:** Reject contradictory empty Plex section responses ([b68a2cb](https://github.com/Reaparr/Reaparr/commit/b68a2cbbb406887ac8117d1a4a1dec3945aa4cdd))
* **WebAPI:** Reject incompatible default library destinations ([c8974d7](https://github.com/Reaparr/Reaparr/commit/c8974d7fa6bb3d91bc08c86f8e13db444b744adc))
* **WebAPI:** Reject incomplete Plex media inventories ([3ee38d4](https://github.com/Reaparr/Reaparr/commit/3ee38d47c68982786458ec28bc69878036251aa2))
* **WebAPI:** Reject invalid saved integration and connection URLs ([cc24cdb](https://github.com/Reaparr/Reaparr/commit/cc24cdbb36b6c9f62d146bd1866dc09f6f261bce))
* **WebAPI:** Reject missing prebuilt frontend inputs before publishing ([083bd01](https://github.com/Reaparr/Reaparr/commit/083bd0140163e466d5cab16b891db64b32990851))
* **WebAPI:** Reject overflowing media overview page offsets ([4838907](https://github.com/Reaparr/Reaparr/commit/483890774c0d58bc7520f3ee3c80cc723331a326))
* **WebAPI:** Reject unconfirmed resume offsets on incomplete downloads ([80a1aec](https://github.com/Reaparr/Reaparr/commit/80a1aec0b74464de378918ec63cfc687d2d109d4))
* **WebAPI:** Reject unsupported integration batches before queue creation ([ba1c8db](https://github.com/Reaparr/Reaparr/commit/ba1c8db58f2f50e053d841a28a5cdf94e2ab1dbf))
* **WebAPI:** Release deleted download progress tracking ([0193976](https://github.com/Reaparr/Reaparr/commit/0193976da3ebd563484d40ab184cc32e8fbc6e59))
* **Web-UI:** Release thumbnail object URLs on session reset ([5e655cc](https://github.com/Reaparr/Reaparr/commit/5e655cc19b15c56c954a5b23eab14840b3d68f0e))
* **Web-UI:** Remove duplicate library sync fixture import ([ed78a3e](https://github.com/Reaparr/Reaparr/commit/ed78a3e99dca6d3036264ea2cd9dc131323b6808))
* **WebAPI:** Remove generated download instructions from update notes ([e4dca86](https://github.com/Reaparr/Reaparr/commit/e4dca86949ffcf52af821f8258db6e78ce43178a))
* **Web-UI:** Remove library sync rows after cancellation ([45c82a2](https://github.com/Reaparr/Reaparr/commit/45c82a2b8cd7ee5570d1aab6ff0dfeb17592178c))
* **Web-UI:** Remove lyrics language from the music filter menu ([e90d195](https://github.com/Reaparr/Reaparr/commit/e90d195540b0292209e007f0b0b686eea5c7086a))
* **WebAPI:** Remove redundant HTTP retry outcome summaries ([b33062c](https://github.com/Reaparr/Reaparr/commit/b33062ccc88999a948a313c75c4432e43da43b34))
* **Web-UI:** Remove shipped telemetry diagnostics and preserve identity ([c2dcf8a](https://github.com/Reaparr/Reaparr/commit/c2dcf8a984275bc4b6782a2812fca044cb3962b1))
* **Web-UI:** Remove the persisted legacy release version ([4ecc172](https://github.com/Reaparr/Reaparr/commit/4ecc172e163996d8ad6ef53aad1dcf7b3cfb7a53))
* **WebAPI:** Remove unsupported Community Qodana PR scan ([14e8d10](https://github.com/Reaparr/Reaparr/commit/14e8d101bff456ac19d4bfc7ac40d5ed441d7646))
* **Web-UI:** Remove unused alert and integration translations ([5c70472](https://github.com/Reaparr/Reaparr/commit/5c70472544f8c00caea860fcf9b141026671126c))
* **Web-UI:** Remove unused telemetry translation keys ([4660093](https://github.com/Reaparr/Reaparr/commit/4660093d04ebecf35051ecf66629443ee075336b))
* **Web-UI:** Render membership-scoped photo album assets ([34ee43e](https://github.com/Reaparr/Reaparr/commit/34ee43e72a751ac1c648576f46a914d7b2a825c5))
* **Web-UI:** Render timestamps in the configured time zone ([17a259c](https://github.com/Reaparr/Reaparr/commit/17a259cd178002abe424cbaed377e518337d6e5b))
* **WebAPI:** Repair /Config ownership and block unsafe Docker startup ([f2f27ca](https://github.com/Reaparr/Reaparr/commit/f2f27ca1ae93e6604d638b1ef89cc4174e9dde48))
* **Web-UI:** Repair CI lint and component test contracts ([841d854](https://github.com/Reaparr/Reaparr/commit/841d854adb64eb3224fe40c93cc74bcd73b50d37))
* **WebAPI:** Repair desktop release workflow shell syntax ([db08b95](https://github.com/Reaparr/Reaparr/commit/db08b953f2234ff138467de07cd2d85879c46f21))
* **WebAPI:** Repair desktop release workflow shell syntax ([07bc9e3](https://github.com/Reaparr/Reaparr/commit/07bc9e351caab86ba28b79c23274036da2e489fb))
* **Web-UI:** Replay only the current setup readiness state ([69f7a18](https://github.com/Reaparr/Reaparr/commit/69f7a18a11e8eb3d6e01b9725370ec99c6d5a7ae))
* **WebAPI:** Report known download failures as torrent errors ([d0add8a](https://github.com/Reaparr/Reaparr/commit/d0add8a1b83ff988c3865bd7feb2db19285bb22f))
* **Web-UI:** Report photo select-all metadata failures ([a44f148](https://github.com/Reaparr/Reaparr/commit/a44f148ae0b2f3a47da7246acbbfcfcef52d3ab1))
* **WebAPI:** Report Plex audio languages instead of assuming English in Torznab releases ([7dab070](https://github.com/Reaparr/Reaparr/commit/7dab070cc550b45e82aa928b14ad2ff0361773b1)), closes [#703](https://github.com/Reaparr/Reaparr/issues/703)
* **WebAPI:** Require eligible Plex account access before syncing libraries ([29dc0bb](https://github.com/Reaparr/Reaparr/commit/29dc0bb638923963ee38898a0be3a409594e1035))
* **WebAPI:** Require Sonarr setup after connection settings change ([40a9159](https://github.com/Reaparr/Reaparr/commit/40a9159a61febf2d5e35f31292c3a9a5707cb1dd))
* **Web-UI:** Require validation for current Plex credentials ([7129415](https://github.com/Reaparr/Reaparr/commit/71294153f9f9db9275d7e1f9fda98e5098f60693))
* **WebAPI:** Reserve servers while download jobs prepare ([4104cb3](https://github.com/Reaparr/Reaparr/commit/4104cb3c4c971824889c2e21ae454cae55038b77))
* **Web-UI:** Reset media filter menu when reopened ([573374a](https://github.com/Reaparr/Reaparr/commit/573374aef9974c80ebddede1f93d2b68dc4dd59b))
* **Web-UI:** Reset the code prompt for each token request ([cffe6a9](https://github.com/Reaparr/Reaparr/commit/cffe6a9600535a667310dd1677e9b3ba10b1ca61))
* **WebAPI:** Resolve folder capacity InspectCode warnings ([b993ab6](https://github.com/Reaparr/Reaparr/commit/b993ab68626dea859542cc86543ab12c6c3f2e47))
* **Web-UI:** Resolve frontend lint errors ([109bdfe](https://github.com/Reaparr/Reaparr/commit/109bdfe198d7552c13d05218f7384e8bd0441001))
* **Web-UI:** Resolve frontend lint failures ([95731a5](https://github.com/Reaparr/Reaparr/commit/95731a52d242a0fb14b9d2ccf765171c76292d0b))
* **WebAPI:** Resolve InspectCode naming, qualifier, and redundant cast warnings ([fb859f2](https://github.com/Reaparr/Reaparr/commit/fb859f203273f514edecb1fcf849d757c2747b38))
* **WebAPI:** Resolve InspectCode warnings ([c1510b5](https://github.com/Reaparr/Reaparr/commit/c1510b55194e655608302713e9d1325c04afb6ad))
* **Web-UI:** Resolve integration and frontend lint errors ([2c3a7f9](https://github.com/Reaparr/Reaparr/commit/2c3a7f931ec6659c9a60316791d1e10c708192fb))
* **Web-UI:** Resolve lint errors in update and background job code ([97a3c01](https://github.com/Reaparr/Reaparr/commit/97a3c01ac732cc995f5bcf4911203ffac228e7a7))
* **WebAPI:** Resolve local parent GUIDs when rating keys are missing ([bbe9c02](https://github.com/Reaparr/Reaparr/commit/bbe9c0282a9e1b3c7a9074f4c49686c2b8379087))
* **WebAPI:** Resolve notification inspections and verify paced delivery ([51967c6](https://github.com/Reaparr/Reaparr/commit/51967c660d1e9ef1f21464d18202b372aa219aec))
* **Web-UI:** Resolve photo layout lint failures ([b8be8d6](https://github.com/Reaparr/Reaparr/commit/b8be8d6754c74035c63f073eef17fd3c6830227c))
* **WebAPI:** Resolve the current Plex connection for image requests ([76f89db](https://github.com/Reaparr/Reaparr/commit/76f89db346aa1bd5871057fff2aa40eb7dfae2b8))
* **WebAPI:** Resolve the runnable image manifest before Unraid update ([a07ea2a](https://github.com/Reaparr/Reaparr/commit/a07ea2aaa20be0c645dbabda9e2025785a647cfc))
* **WebAPI:** Resolve warnings and require clean InspectCode ([fdb62fd](https://github.com/Reaparr/Reaparr/commit/fdb62fdb1f9aed160677cad72dc07392cc3e09bb))
* **Web-UI:** Respect download snapshot sequence watermarks ([ac60156](https://github.com/Reaparr/Reaparr/commit/ac601565264030cdae3a070e52b915a35aeaa9f9))
* **Web-UI:** Respect mixed music download confirmations ([a579961](https://github.com/Reaparr/Reaparr/commit/a579961c327c9b1505572a06fb8336944276a193))
* **WebAPI:** Respect the remaining Windows path budget for temporary files ([f86523e](https://github.com/Reaparr/Reaparr/commit/f86523ef0f8f5b2c7ec39a79c58546ec741fc47a))
* **WebAPI:** Restore DASH downloader execution on Linux and verify Docker packaging ([1f7682a](https://github.com/Reaparr/Reaparr/commit/1f7682a6ff3faa32d34a2d6373c15182a9ba107f))
* **Web-UI:** Restore dialog and tree table type contracts ([e92032a](https://github.com/Reaparr/Reaparr/commit/e92032a62ed1ab05290a33a582a498e8acdda075))
* **Web-UI:** Restore directory browser keyboard focus ([8b10c5f](https://github.com/Reaparr/Reaparr/commit/8b10c5f09bb663956a0a8c03d5768b76d937c244))
* **Web-UI:** Restore notification history after reconnect ([ecda170](https://github.com/Reaparr/Reaparr/commit/ecda170a7a1d77d7ef3453f13be04ef4909eabf8))
* **Web-UI:** Restore overview state when returning from details ([18bf700](https://github.com/Reaparr/Reaparr/commit/18bf70036911ba5b4fc0e63a6922cca216459c6c))
* **Web-UI:** Restore photo surface typing after reconciliation ([40fe013](https://github.com/Reaparr/Reaparr/commit/40fe013afec66ba84c5505edb211e2bbe93f25a4))
* **WebAPI:** Restore Plex SDK HTML error compatibility ([64e8cdc](https://github.com/Reaparr/Reaparr/commit/64e8cdc3d2d14f1e1046d111f4505d7a84b7e438))
* **Web-UI:** Restore PostHog App version telemetry ([71b9fe1](https://github.com/Reaparr/Reaparr/commit/71b9fe167b182eef43148995c9f7c3d8f0786490))
* **Web-UI:** Restore PrimeVue dark mode selector ([eba44b0](https://github.com/Reaparr/Reaparr/commit/eba44b06718451ec1f852ebf707c6e0d50243c05))
* **Web-UI:** Restore schedule after failed saves ([cc61f24](https://github.com/Reaparr/Reaparr/commit/cc61f246c6d9e3e384b7d9133432474b936f7c0c))
* **WebAPI:** Restore scheduled media snapshot rebuilds ([ffc1d90](https://github.com/Reaparr/Reaparr/commit/ffc1d9040f6ee5262fc85f4a4ee2c33b0ecc74f9))
* **WebAPI:** Restore scoped Plex retry and timeout behavior ([fd06d41](https://github.com/Reaparr/Reaparr/commit/fd06d41487d74605bb600a9b5c1a10f6a9b0ffbc))
* **Web-UI:** Restore scroll once in the active overview view ([8060a01](https://github.com/Reaparr/Reaparr/commit/8060a0120e77b8defa39a3302d56e697572f17a4))
* **Web-UI:** Restore setup label and align Sonarr card assertions ([1d44da6](https://github.com/Reaparr/Reaparr/commit/1d44da6c931c5a8ef6e390b0166353686ce17179))
* **Web-UI:** Restore the English photo viewer counter ([e6d87e9](https://github.com/Reaparr/Reaparr/commit/e6d87e9cd040fd5a09edf995ca7d13f481364ef0))
* **Web-UI:** Restore writable video file selection ([041210e](https://github.com/Reaparr/Reaparr/commit/041210e87b3293ba09b6f3e49298c5a62825f45a))
* **WebAPI:** Restrict fixture converter construction ([e27d13e](https://github.com/Reaparr/Reaparr/commit/e27d13e85a5f3afacf92043a2e7aefc745921998))
* **WebAPI:** Restrict SPA fallback to browser navigation ([676994e](https://github.com/Reaparr/Reaparr/commit/676994ee5d04b50c37568a2ca8d83ea143d84ddf))
* **WebAPI:** Resume paused movie and episode parts after the download handoff ([6695d49](https://github.com/Reaparr/Reaparr/commit/6695d496ece3deadef2344a4edb32eb6507b7d33))
* **Web-UI:** Resynchronize background activity on page load and SignalR reconnect ([1ca114a](https://github.com/Reaparr/Reaparr/commit/1ca114a10712703097db4c83d65d7dd19b418ad7)), closes [#691](https://github.com/Reaparr/Reaparr/issues/691)
* **WebAPI:** Retain delayed retries for failed move jobs ([303265e](https://github.com/Reaparr/Reaparr/commit/303265eddf28a3a6f901aa8d00f94f5b2470870f))
* **WebAPI:** Retain disabled-library downloads for Stop and preserve key lookup order ([bcea385](https://github.com/Reaparr/Reaparr/commit/bcea38542fafdaf4db63fe44fe0b33a75a6fe84f))
* **WebAPI:** Retain failed media families in follow-up rebuilds ([23a9da0](https://github.com/Reaparr/Reaparr/commit/23a9da04a3b0d35d5748a039f213e863b261c73a))
* **Web-UI:** Retain selected identities across forced photo refreshes ([2dc33d7](https://github.com/Reaparr/Reaparr/commit/2dc33d70149cc4ddcae70984dfe98e13f26d4f82))
* **Web-UI:** Retry loading notification event definitions ([ad9d163](https://github.com/Reaparr/Reaparr/commit/ad9d163ccc2a5da97b2ca7febeb36ab6fae93779))
* **WebAPI:** Retry storage failures and expose download recovery actions ([dcef1df](https://github.com/Reaparr/Reaparr/commit/dcef1dfe99d060abf500388388286964a85a6fdc))
* **WebAPI:** Retry transient library sync scheduling failures ([df8180f](https://github.com/Reaparr/Reaparr/commit/df8180fa8cb3605246b6281921267eb022f0c39c))
* **Web-UI:** Return directly opened movie and TV details to the library ([659d98f](https://github.com/Reaparr/Reaparr/commit/659d98f2f38fdaf9b9c93eb7a98c78078e5c4252))
* **WebAPI:** Return failed result for ineligible music comparisons ([4ffbba6](https://github.com/Reaparr/Reaparr/commit/4ffbba66089128b9dfe00394cf654b655e4c090e))
* **WebAPI:** Return library after unchanged music refresh ([457549c](https://github.com/Reaparr/Reaparr/commit/457549c98afd12c47a34223fa5a5e01e0cf082f9))
* **WebAPI:** Return the recognized torrent-add failure marker ([0dbd267](https://github.com/Reaparr/Reaparr/commit/0dbd2672b8d2ae1372aee90ef1e3e2f8fa568ef1))
* **WebAPI:** Return torrent failure when uploaded media was removed ([cc5d04c](https://github.com/Reaparr/Reaparr/commit/cc5d04c2a8b76197816944e5daffc14c601741e7))
* **WebAPI:** Revoke stale authentication cookies after credential changes ([a90a374](https://github.com/Reaparr/Reaparr/commit/a90a374e67a16560223ae3da2ed800347cc93a9c))
* **WebAPI:** Round progress percentages in decimal ([65f21b5](https://github.com/Reaparr/Reaparr/commit/65f21b5041de9286671e3f75e577ca1794d80940))
* **Web-UI:** Route PostHog browser events through first-party aliases ([a90ac5b](https://github.com/Reaparr/Reaparr/commit/a90ac5b7dda1c365739ce934c6f6d2771b5720af))
* **WebAPI:** Run host cleanup before desktop update exit ([22674ad](https://github.com/Reaparr/Reaparr/commit/22674ad31c26375722b2e699cee96142089022fd))
* **WebAPI:** Run Qodana with the Community .NET linter ([85ae039](https://github.com/Reaparr/Reaparr/commit/85ae039da60baaf5714cea79585f93ea1a0eca60))
* **Web-UI:** Save download preferences on the first server edit ([9a1ee07](https://github.com/Reaparr/Reaparr/commit/9a1ee078f3cbe7da15fa1de25345b1bf169b5d4f))
* **WebAPI:** Save incomplete chunk progress and reject unverifiable downloads ([7109ed7](https://github.com/Reaparr/Reaparr/commit/7109ed71c269bca4bcb619cf41d754c7ba76fcdd))
* **Web-UI:** Save server aliases from the editable dialog title ([2f07c83](https://github.com/Reaparr/Reaparr/commit/2f07c83f4d93813a9d1fc1016e3fe6740c185f0a))
* **WebAPI:** Scope background command dependency lifetimes ([f74eab3](https://github.com/Reaparr/Reaparr/commit/f74eab32ac5eebb20443dbf2770db1b58f0ce581))
* **WebAPI:** Scope download restarts to their original Plex source ([581be3b](https://github.com/Reaparr/Reaparr/commit/581be3bca29959610fc33cb789a46e5948be203b))
* **WebAPI:** Scope header authentication services to each request ([30b8382](https://github.com/Reaparr/Reaparr/commit/30b838266b9851f0e7f38d72747f32e723dd0292))
* **Web-UI:** Scope integration requests to their dialog owner ([db4e625](https://github.com/Reaparr/Reaparr/commit/db4e6253ebc8d1e3f90ba6c99a15313fda4c2422))
* **WebAPI:** Scope movie and other video retention to each selection ([7bc269b](https://github.com/Reaparr/Reaparr/commit/7bc269b9289644de9b53699f1d300dc1cbb66e21))
* **WebAPI:** Scope pipeline watchdog to the current run attempt ([33f818c](https://github.com/Reaparr/Reaparr/commit/33f818cd64452a749664bcab5429426a1f12e702))
* **WebAPI:** Scope TV download root reuse to the Plex server ([4b1e6ed](https://github.com/Reaparr/Reaparr/commit/4b1e6ed722b0bfe9ce9de4f8f469e6b3c1c36523))
* **Web-UI:** Select complete media ranges across pages ([6491823](https://github.com/Reaparr/Reaparr/commit/6491823100d054ccdb4ee808f25b9a2d731f629b))
* **Web-UI:** Select one complete movie version for download ([1d9403f](https://github.com/Reaparr/Reaparr/commit/1d9403f10a711a1f847445662ef54cda21bc59dc))
* **Web-UI:** Separate download schedule speed zones ([6dc139c](https://github.com/Reaparr/Reaparr/commit/6dc139ceae49161754df4a926f8f23988001109b))
* **Web-UI:** Separate metadata and media request lifetimes ([6afbc5d](https://github.com/Reaparr/Reaparr/commit/6afbc5d67f69dd6e9403bdd5fbc5167c5c9ed6e6)), closes [#4](https://github.com/Reaparr/Reaparr/issues/4) [#698](https://github.com/Reaparr/Reaparr/issues/698)
* **Web-UI:** Separate overview totals from loaded page counts ([0f3fd59](https://github.com/Reaparr/Reaparr/commit/0f3fd59f4ac33fc43e1df12c5ddd82fce4c8e2bc))
* **WebAPI:** Separate PR build checks from release publishing ([6f74d7b](https://github.com/Reaparr/Reaparr/commit/6f74d7bcd8cc7a21703ead726f80d11a467ee1fc))
* **WebAPI:** Serialize photo asset kinds as documented strings ([042d838](https://github.com/Reaparr/Reaparr/commit/042d838954f383c3b2886d51ce68d9cabe39c09d))
* **WebAPI:** Share log event identity between history and live delivery ([4219c24](https://github.com/Reaparr/Reaparr/commit/4219c24234ec8d69d6abbe035b0224a0eb85e9f1))
* **Web-UI:** Share sort metadata before combined media refresh ([1c84a2f](https://github.com/Reaparr/Reaparr/commit/1c84a2fe598fae631a0149a29205b3ae864a90a2))
* **Web-UI:** Show download recovery controls and prune empty branches ([2bf5bde](https://github.com/Reaparr/Reaparr/commit/2bf5bde6c0410fd1efe819e519918022c4686f0f))
* **Web-UI:** Show inline verification failure before retry ([87900c7](https://github.com/Reaparr/Reaparr/commit/87900c7b860f3020ff45a19dc417f412582890b6))
* **Web-UI:** Show Plex last-seen date and time ([5983f44](https://github.com/Reaparr/Reaparr/commit/5983f44057ffa89a9b5fce8912119fb7ae162515))
* **Web-UI:** Show rejected source availability changes ([acafa1e](https://github.com/Reaparr/Reaparr/commit/acafa1e1601c000deb326c6803ecf835deda66df))
* **Web-UI:** Show toast notifications when updating Reaparr credentials ([7094779](https://github.com/Reaparr/Reaparr/commit/7094779eae583269f4e35b0567be956bac12268a)), closes [#430](https://github.com/Reaparr/Reaparr/issues/430)
* **WebAPI:** Simplify error handling for SDK and Plex API exceptions ([ed93852](https://github.com/Reaparr/Reaparr/commit/ed938523471fe3f550541fedd1a602d5de961efc))
* **Web-UI:** Simplify photo poster labels and folder controls ([511cecc](https://github.com/Reaparr/Reaparr/commit/511cecc25299e305a4841f26cc9c84c045acc296))
* **Web-UI:** Size photo previews for the current viewport ([db2d931](https://github.com/Reaparr/Reaparr/commit/db2d931acbd70703bb4cf3b2be1ec1174cba0c3f))
* **Web-UI:** Skip desktop messages when the Photino bridge is unavailable ([a3fe4e0](https://github.com/Reaparr/Reaparr/commit/a3fe4e01325019326719e154980664cada8f46cb))
* **WebAPI:** Skip empty episode expansion ([33b1ef9](https://github.com/Reaparr/Reaparr/commit/33b1ef9a53f3aed2650b97d61cc463ebf33f01f7))
* **WebAPI:** Skip empty library comparison invalidation ([38f4256](https://github.com/Reaparr/Reaparr/commit/38f4256b1b84a537a7fc3cfe127fc160b15497df))
* **WebAPI:** Skip empty library sync after server inspection ([7ca4cf9](https://github.com/Reaparr/Reaparr/commit/7ca4cf9989d65f2a87d3f30105f41aa302e07ef3))
* **WebAPI:** Skip empty seasons before creating TV downloads ([55c595e](https://github.com/Reaparr/Reaparr/commit/55c595ec9dc58fdbc744c6e59e2075380891ce9b))
* **WebAPI:** Skip existing episode parts during task generation ([dca094f](https://github.com/Reaparr/Reaparr/commit/dca094ffa90f83ad0feb3198b8946ab5b8dabf9b))
* **WebAPI:** Skip fully queued seasons when expanding episode downloads ([3fa2e36](https://github.com/Reaparr/Reaparr/commit/3fa2e365079b33a7348f0197da4f6c01bd37f21c))
* **WebAPI:** Skip impossible computed owner paths during download cleanup ([377d7fe](https://github.com/Reaparr/Reaparr/commit/377d7fedc49befe835cb9e295896d814a15b9e3a))
* **WebAPI:** Skip no-op database migrations ([0438a70](https://github.com/Reaparr/Reaparr/commit/0438a705828eeaba68b54bb3f69ff70ead989b41))
* **WebAPI:** Skip seasonless shows before creating download roots ([6cc59a9](https://github.com/Reaparr/Reaparr/commit/6cc59a9cf821f735cd6a2bbcdc1f8ce7838ba8e0))
* **Web-UI:** Skip thumbnail requests until server access returns ([17381c1](https://github.com/Reaparr/Reaparr/commit/17381c1905aef381076eb6198dee247180f0a4f1))
* **WebAPI:** Specify the solution for Qodana analysis ([b524c49](https://github.com/Reaparr/Reaparr/commit/b524c49f0f36d75c74b080bb82a2ecfd9db47a30))
* **Web-UI:** Split chunk-recovery router hooks to satisfy ESLint ([9036fa4](https://github.com/Reaparr/Reaparr/commit/9036fa4a89ec0e1deaab65370cbd153a6b272b23))
* **WebAPI:** Split Cypress tests across four workers ([bd1cabb](https://github.com/Reaparr/Reaparr/commit/bd1cabb1ad10f92033d587961a330b92e62eb150))
* **Web-UI:** Stabilize frontend integration coverage ([70260cc](https://github.com/Reaparr/Reaparr/commit/70260cc0c721e948d38fc610782d62b6f77311dd))
* **WebAPI:** Stop automatic retries and duplicate logging for rejected DASH streams ([446fef9](https://github.com/Reaparr/Reaparr/commit/446fef995fa5081be2411857a2cf9fe8bd9035d3))
* **WebAPI:** Stop update checks from rebroadcasting notifications ([61747e0](https://github.com/Reaparr/Reaparr/commit/61747e00b9648736c29901564557a8d44569a85a))
* **WebAPI:** Supply scoped language aliases for matching media filter selections ([c5cd365](https://github.com/Reaparr/Reaparr/commit/c5cd365f47f921ce1f808f1ddb9fb0a264d5a256))
* **WebAPI:** Support nested photo albums and folders during library sync ([0ffb9d6](https://github.com/Reaparr/Reaparr/commit/0ffb9d697f680880a478b28705e462bdfaa3acae))
* **Web-UI:** Suppress connectivity error popups ([b850478](https://github.com/Reaparr/Reaparr/commit/b8504783587f71659208013f7fa6259f9f706bf3))
* **WebAPI:** Track committed revocations and stabilize movie selection ([3094032](https://github.com/Reaparr/Reaparr/commit/3094032db729a13bf92d08811e1f7f5b45b41d60))
* **Web-UI:** Translate notification integration settings ([fdd64dc](https://github.com/Reaparr/Reaparr/commit/fdd64dc99b7aa23e4e0d40dc6bff95380089d925))
* **WebAPI:** Treat refused Plex connections as expected failures ([9c0f225](https://github.com/Reaparr/Reaparr/commit/9c0f2256726490ce83f224529c40669ad53f4548))
* **WebAPI:** Undo newly scheduled downloads after failed switches ([77125da](https://github.com/Reaparr/Reaparr/commit/77125dae4ccfa3ff52ac4aab9b6d7f2147d05d26))
* **Web-UI:** Update Cypress action for Node 24 readiness ([fa23cc3](https://github.com/Reaparr/Reaparr/commit/fa23cc329d0b0d1d8bf9834f0902f6c7e6a184ec))
* **WebAPI:** Update DownloadTaskUpdates to ensure an update happens ever 1 second ([b18e000](https://github.com/Reaparr/Reaparr/commit/b18e000d4b4c4906f95947b57193cf39503113ab))
* **WebAPI:** Upgrade OpenPlexApi to 0.4.1-preview and handle omitted network flags ([3cbc638](https://github.com/Reaparr/Reaparr/commit/3cbc6389965b6b1ca2bdb1049cd42dbb6b620ba3))
* **WebAPI:** Upgrade OpenPlexApi to 0.4.2-preview to accept inherited title flags ([2afcfa1](https://github.com/Reaparr/Reaparr/commit/2afcfa10ad16d2b5d8ba1c8e7c0442d71e45ed54))
* **Web-UI:** Use compact cancel icon with tooltip ([8e3f667](https://github.com/Reaparr/Reaparr/commit/8e3f6674e86f12a10efee505175fdb6b01d54076))
* **WebAPI:** Use DASH manifest quality for filenames and report Plex stream decisions accurately ([96992c6](https://github.com/Reaparr/Reaparr/commit/96992c62796503b11bf34c50d387355e6e6dc129))
* **WebAPI:** Use installation egress for PostHog GeoIP ([767ed15](https://github.com/Reaparr/Reaparr/commit/767ed15371e61a1ad80383f1bd0141bfc23a4bb7))
* **WebAPI:** Use the seeded database in memory fixture factories ([f3097e7](https://github.com/Reaparr/Reaparr/commit/f3097e7d769519b4b5af4efd7e2dbd361c82a3c8))
* **Web-UI:** Use unquoted numeric keys in activity test fixtures ([cf0e67f](https://github.com/Reaparr/Reaparr/commit/cf0e67fefd683c45230ed5c553d4f0547da90146))
* **WebAPI:** Validate downloads against transfer size ([03fdf40](https://github.com/Reaparr/Reaparr/commit/03fdf404a2cb737139de251d9524a20aac18584a))
* **WebAPI:** Validate existing file sizes before completing moves ([4278e9a](https://github.com/Reaparr/Reaparr/commit/4278e9ab8e72bafd36b83352ddc510b3995ec952))
* **WebAPI:** Validate partial artifacts before resuming downloads ([5f5bbed](https://github.com/Reaparr/Reaparr/commit/5f5bbedf7697a83c36b8e179f2b43a772522bdc4))
* **WebAPI:** Validate passwords before changing usernames ([8b97561](https://github.com/Reaparr/Reaparr/commit/8b97561eea9dd997ce1173747d59bff77fd59533))
* **WebAPI:** Validate torrent source identity before creating downloads ([4861870](https://github.com/Reaparr/Reaparr/commit/48618705b230604def2f9e9a9a98914d76235899))
* **WebAPI:** Verify Unraid rollout image and readiness ([1714d66](https://github.com/Reaparr/Reaparr/commit/1714d6602852fcab85560e8b3b893571b815cc1d))
* **WebAPI:** Wait for hosted shutdown before deleting test fixtures ([efc3199](https://github.com/Reaparr/Reaparr/commit/efc3199d0149739e4f53cae9084aede1b721a024))
* **Web-UI:** Wait for loaded settings before redirecting to setup ([30bec3c](https://github.com/Reaparr/Reaparr/commit/30bec3c851d97563ff69d3bfd64fa03cd0ad6147))
* **WebAPI:** Wait for the download queue during host shutdown ([d825a45](https://github.com/Reaparr/Reaparr/commit/d825a45b4c1edf193306381205e52627ecd9e8b1))
* **WebAPI:** Wake download queue when retry cooldown expires ([7d56c73](https://github.com/Reaparr/Reaparr/commit/7d56c7389040a72c16292fbc0623ac67ff4d70e6))
* **WebAPI:** Widen PlexApiMediaId and PlexApiPartId to 64-bit integers ([7285c67](https://github.com/Reaparr/Reaparr/commit/7285c67fdc88cb4b475d77c19eb66b14e60bab06))


### Features

* **Web-UI:** Add audio and lyrics language filters to music libraries ([e243ca6](https://github.com/Reaparr/Reaparr/commit/e243ca65607cb704b76bfeaf308b7254c5f6bb44))
* **WebAPI:** Add audio and subtitle filters and centralize stream language metadata ([cc5be21](https://github.com/Reaparr/Reaparr/commit/cc5be219907b7e07d88779e10864b64be7750d59))
* **WebAPI:** Add build date to application metadata ([055e36c](https://github.com/Reaparr/Reaparr/commit/055e36c2929f9b2b0a8ef08401ba8cf438dbf24e))
* **WebAPI:** Add database migration progress logging ([70df793](https://github.com/Reaparr/Reaparr/commit/70df793be62428c10e170ee7e4b7ebc83a8c6d27))
* **WebAPI:** Add download tables to GitHub releases ([6a01189](https://github.com/Reaparr/Reaparr/commit/6a011898b25c89fb91d8e36e3a326aded2f67eb3)), closes [#601](https://github.com/Reaparr/Reaparr/issues/601)
* **Web-UI:** Add forge preview HTML with animated logo and controls ([00d5883](https://github.com/Reaparr/Reaparr/commit/00d5883895d88989b210cb16434a0e415b6abb13))
* **Web-UI:** Add fullscreen photo Dock and wheel zoom controls ([c0167b9](https://github.com/Reaparr/Reaparr/commit/c0167b997950b786d8eb0f40918f23d8309b43bb))
* **Web-UI:** Add language filters, persistent favorites and on-demand actor loading ([a83da4d](https://github.com/Reaparr/Reaparr/commit/a83da4d976eb4781373f455bcac0c293a25cd8c2)), closes [#589](https://github.com/Reaparr/Reaparr/issues/589)
* **Web-UI:** Add library sync countdown and media type tooltips ([4ced531](https://github.com/Reaparr/Reaparr/commit/4ced531efb12d7e9b6c6f5d497eecb9a5bc46a29))
* **Web-UI:** Add media comparison details and error handling ([0c02c4b](https://github.com/Reaparr/Reaparr/commit/0c02c4b963e08c77b89b4f986e1d5dc315eacdf6))
* **WebUI:** Add notification integration components and tests ([0686512](https://github.com/Reaparr/Reaparr/commit/068651264587f146143aaa170c60c09fcfd81012))
* **WebAPI:** Add notification integration models and endpoints for Apprise and Webhook ([86e3692](https://github.com/Reaparr/Reaparr/commit/86e3692c7ba4ba3aaf73e0b8f14f43671d110f06))
* **Web-UI:** Add Server Stats views and PNG export ([986f613](https://github.com/Reaparr/Reaparr/commit/986f613abea5ba5be373c496ad80e5d1605ac575))
* **WebAPI:** Add support for additional download task types in processing ([dd8bbcb](https://github.com/Reaparr/Reaparr/commit/dd8bbcbcc1daae2c5265f78aaa0c4fa67da20e0b))
* **Web-UI:** Add support for music, photos, and other videos folder paths ([177cf5b](https://github.com/Reaparr/Reaparr/commit/177cf5baa8b6b6d6b8155fb5c3e7d35858e94292))
* **WebAPI:** Add unmapped-only filter for photo assets query ([7033d45](https://github.com/Reaparr/Reaparr/commit/7033d4552029a6d8cc4510bc4ca70f5ca480772e))
* **WebAPI:** Consolidate notification event categories ([386e293](https://github.com/Reaparr/Reaparr/commit/386e2939a3cd199ad56004cd4e5a7ab3902556a0))
* **Web-UI:** Enhance download management with original media selection ([53cbb4d](https://github.com/Reaparr/Reaparr/commit/53cbb4d396e70113012009e826ad707a83e20a0d))
* **WebAPI:** Enhance error handling in Axios setup and improve alert dialog functionality ([494ce8c](https://github.com/Reaparr/Reaparr/commit/494ce8c5e56f608ca1749ca95823650328b09630))
* **Web-UI:** Enhance library sync job handling and UI feedback when a Library is already syncing ([3183f55](https://github.com/Reaparr/Reaparr/commit/3183f553b68513f998080a9b7733687f4791894a))
* **Web-UI:** Enhance loading experience with dynamic messages and improved splash screen ([65cf008](https://github.com/Reaparr/Reaparr/commit/65cf00871a02221e509cd245a38c85f0f816d2f2))
* **Web-UI:** Enhance media confirmation settings for music and photos ([c251e3e](https://github.com/Reaparr/Reaparr/commit/c251e3ec55a3d015fae574c85459e2d8bb2fba5a))
* **WebAPI:** Enhance media query filters with audio and subtitle language support ([5f3f380](https://github.com/Reaparr/Reaparr/commit/5f3f38030b7723154cda4b7afa1244adc9c92b35))
* **WebAPI:** Enhance user settings management with additional confirmation options ([104ad08](https://github.com/Reaparr/Reaparr/commit/104ad08ce4a869f6fc41b8c56869940e64ea2a7a))
* **Web-UI:** Explain Plex pass requirements and offer download retry ([33c1ede](https://github.com/Reaparr/Reaparr/commit/33c1ede7fa893b77def974ab479a2769fa0a738e))
* **WebAPI:** Filter music by audio and lyrics language ([55dc8dd](https://github.com/Reaparr/Reaparr/commit/55dc8dd7a6ebfedfee2c7f530db212bc7919d4b6))
* **Web-UI:** Implement download limit schedule management feature ([0e5c8ed](https://github.com/Reaparr/Reaparr/commit/0e5c8ed61acb71a661519c9a4712ebdb80c908ff))
* **WebAPI:** Implement download speed limit management and scheduling ([1e89077](https://github.com/Reaparr/Reaparr/commit/1e89077488f620661eb02f420037207750b3855c))
* **WebAPI:** Implement end-to-end photo browsing ([c669379](https://github.com/Reaparr/Reaparr/commit/c669379a98651573314441967f75398113c4ba1f))
* **WebAPI:** Implement GetPhotoAssetImage endpoint for streaming photo assets ([94858f7](https://github.com/Reaparr/Reaparr/commit/94858f709dbce805afe3359bf31521cea8b0fa04))
* **Web-UI:** Implement media overview for music and photos ([3a3d8d1](https://github.com/Reaparr/Reaparr/commit/3a3d8d157a93f02a185ba56a1f37500f127f74e6))
* **WebAPI:** Implement music library comparison functionality ([3c66600](https://github.com/Reaparr/Reaparr/commit/3c666006c561e5cea23c2473b348791b290728e5))
* **WebAPI:** Implement music library comparison functionality ([1f7023e](https://github.com/Reaparr/Reaparr/commit/1f7023ec9a81b25fc33ad19dd759ba6e195a2607))
* **WebAPI:** Implement notification for Plex account credential rejection ([576db0b](https://github.com/Reaparr/Reaparr/commit/576db0b549c5a823c6e4c2931d7ee0d93d40158f))
* **WebAPI:** Implement recursive photo folder resolution and browsing logic ([e21ef6e](https://github.com/Reaparr/Reaparr/commit/e21ef6e17d02ceb41f9186c25852bf5d20a0b44a))
* **WebAPI:** Implement telemetry configuration and integration ([9f48b64](https://github.com/Reaparr/Reaparr/commit/9f48b641598aca114de4ef87a69afcf54248823d))
* **Web-UI:** Improve account dialog accessibility and layout responsiveness ([6fd9f34](https://github.com/Reaparr/Reaparr/commit/6fd9f34ed3f57eab5f11046b7d7b46ebcfc6609d))
* **WebAPI:** Include Plex Pass and Remote Watch Pass details in account responses ([8a70c24](https://github.com/Reaparr/Reaparr/commit/8a70c24d5f6e67061a5e897c8a085dbeba4e856d))
* **WebAPI:** Integrate notification tracking for library sync events ([77f48a3](https://github.com/Reaparr/Reaparr/commit/77f48a31a866a03980ab0a152c132de629faa30c))
* **Web-UI:** Integrate photo browsing functionality ([b2d2006](https://github.com/Reaparr/Reaparr/commit/b2d2006f1d058dbe06e7ed6a8acfcb06efd09276))
* **Web-UI:** Introduce download schedule management functionality ([90999af](https://github.com/Reaparr/Reaparr/commit/90999af99ea08566bfedcd12781ca7c10bda1e68))
* **Web-UI:** Link download titles to source media ([17678f4](https://github.com/Reaparr/Reaparr/commit/17678f43df5663d62ed1f292107cc94425be0258))
* **WebAPI:** Notify after discovering a saved Plex server ([e639a14](https://github.com/Reaparr/Reaparr/commit/e639a145fa62d07af9a417ad84d478cad498ade7))
* **Web-UI:** Organize notification types by category ([35774e0](https://github.com/Reaparr/Reaparr/commit/35774e0be4ba9c5b3bb9bde9cc01dfda8eed4fdc))
* **WebAPI:** Publish download notifications from saved status transitions ([2150045](https://github.com/Reaparr/Reaparr/commit/21500458a05cc0db51ecfa912b144977b03810e4))
* **WebAPI:** Publish startup runtime and build profiles ([5a4ac8a](https://github.com/Reaparr/Reaparr/commit/5a4ac8a140bcf1d2d6d5243e96ab889910bc3fb9))
* **WebAPI:** Recover notification integration and backend changes ([87ec744](https://github.com/Reaparr/Reaparr/commit/87ec744b813fd7fbdc1e5560550c90d57ffc38bc))
* **Web-UI:** Recover notification integration and frontend changes ([2cc7b68](https://github.com/Reaparr/Reaparr/commit/2cc7b68cb8bafd0d543dfecfe57406aa77a63e10))
* **WebAPI:** Release Reaparr 1.0 ([bb4cc06](https://github.com/Reaparr/Reaparr/commit/bb4cc063702d529f85993f12a767536171bf299e))
* **WebAPI:** Report Plex pass requirements as a distinct download status ([3312033](https://github.com/Reaparr/Reaparr/commit/33120338ebd438c20e5ab0b15fbea9bd02e9dff8))
* **WebAPI:** Restore notification integration backend changes ([f03cf0c](https://github.com/Reaparr/Reaparr/commit/f03cf0c101f7e41688245dff5cf8e3912c15e89f))
* **Web-UI:** Show folder path storage capacity ([8ce460e](https://github.com/Reaparr/Reaparr/commit/8ce460ead94c80f4dbdeac653a591d08fd3b1bfa))
* **Web-UI:** Show Plex subscription badges and clarify token validation dialogs ([98631e8](https://github.com/Reaparr/Reaparr/commit/98631e8d92ed5abdfbe8e07e8b4e911cd27f0023))
* **Web-UI:** Show progress during directory navigation ([b755ffe](https://github.com/Reaparr/Reaparr/commit/b755ffeb5b914199653c353e3eacb4c6649112f0))
* **Web-UI:** Stop and delete selected downloads per server table ([c8bc31b](https://github.com/Reaparr/Reaparr/commit/c8bc31bf53f79f75c63a66361e5be4a6e7d4568a)), closes [#594](https://github.com/Reaparr/Reaparr/issues/594)
* **WebAPI:** The library sync totals shown and ETA are now much more accurate ([1949df7](https://github.com/Reaparr/Reaparr/commit/1949df7701472c3fc6ecb60e6c8189ae942a77b9))
* **WebAPI:** Wire instance lifecycle notifications ([17799f6](https://github.com/Reaparr/Reaparr/commit/17799f684a54d5a0b3641b194c0bc164bf663e25))


### Performance Improvements

* **Application:** Advance library sync queue once on completion ([96f62bc](https://github.com/Reaparr/Reaparr/commit/96f62bca53efb7c2455a0986d3d27a3b1c43f18e))
* **WebAPI:** Aggregate scoped library counters in SQLite ([4e2760a](https://github.com/Reaparr/Reaparr/commit/4e2760acf0113295ef8d2eeca615aaefc55aa159))
* **WebAPI:** Allocate HTTP handler mocks on demand ([e73263e](https://github.com/Reaparr/Reaparr/commit/e73263ec8a2791cdec911e2bc207aaafa6d90157))
* **WebAPI:** Batch download deletion retirement and SignalR patches ([ceb5fb8](https://github.com/Reaparr/Reaparr/commit/ceb5fb8f8b29025983e77d1d6a6653ce4e92d1d6))
* **WebAPI:** Batch download task IDs and reuse resolved keys when stopping ([558224c](https://github.com/Reaparr/Reaparr/commit/558224c626abf719a62c459c9b669a7fccd3a50a))
* **WebAPI:** Batch duplicate movie download lookups ([919db97](https://github.com/Reaparr/Reaparr/commit/919db971d22d9d7f0ad5fb846b9f6b3259d48c97))
* **WebAPI:** Batch existing artist task lookups ([09c5e6b](https://github.com/Reaparr/Reaparr/commit/09c5e6b9647f0ffb25a5a7edd18742ec9bbead10))
* **WebAPI:** Batch library refresh identity and ownership reads ([cd79866](https://github.com/Reaparr/Reaparr/commit/cd79866988fa45e4fff5f928c8a3427c98009506))
* **WebAPI:** Batch library title lookups for revoked access ([e08812b](https://github.com/Reaparr/Reaparr/commit/e08812bc1aaf1f3f3325629282b7bc2e3c844cee))
* **WebAPI:** Batch photo folder total requests ([6a2d8b5](https://github.com/Reaparr/Reaparr/commit/6a2d8b5126d90c54f8b56ebf83a9d2310c3cc3c1))
* **WebAPI:** Batch TV comparisons and select one owned show ([a47b25f](https://github.com/Reaparr/Reaparr/commit/a47b25fa1dc75a89ba862786aca0d52f488aced9)), closes [#627](https://github.com/Reaparr/Reaparr/issues/627)
* **WebAPI:** Bound Torznab RSS release candidates ([e02b5bd](https://github.com/Reaparr/Reaparr/commit/e02b5bdd5d79476d54ad836236e6855847522633))
* **Web-UI:** Cache photo folder and album navigation results ([7825ce4](https://github.com/Reaparr/Reaparr/commit/7825ce4a44d3c89071ea4af993f4587ee8328691))
* **Web-UI:** Cancel abandoned thumbnail transfers ([d0844db](https://github.com/Reaparr/Reaparr/commit/d0844dbad65c8d6b4f7f0352c8a337e10600b2a8))
* **WebAPI:** Count and sum matching movies in one query ([866ebbe](https://github.com/Reaparr/Reaparr/commit/866ebbe6c3c60a0d5bce38b554a5d7c799907cb7))
* **WebAPI:** Deduplicate library history keys before loading them ([e509418](https://github.com/Reaparr/Reaparr/commit/e509418e78a0cbb170fb8a9a51e62a129661fb2f))
* **WebAPI:** Defer desktop release notes until an update is available ([6ed5788](https://github.com/Reaparr/Reaparr/commit/6ed5788bcd89354b7b7461b7ef20ea0b71e9bcb9))
* **WebAPI:** Derive queue targets directly from requested servers ([da37f82](https://github.com/Reaparr/Reaparr/commit/da37f82a8b8d1983e2d1aea7464a9c5eae457dd5))
* **Web-UI:** Enhance download table rendering and state management making download updates much faster ([9ebaaa2](https://github.com/Reaparr/Reaparr/commit/9ebaaa2dd2bc58d42aaaaa2be845edc812b6646b))
* **WebAPI:** Evaluate test seed configuration once ([5cfd495](https://github.com/Reaparr/Reaparr/commit/5cfd495a770b368fc45da62a7702810a53bc8bb6))
* **Web-UI:** Filter access history without redundant reloads ([291566b](https://github.com/Reaparr/Reaparr/commit/291566be0a221152597c86f7796363d27714a0c7))
* **WebAPI:** Filter excluded directories before permission probes ([6cdc181](https://github.com/Reaparr/Reaparr/commit/6cdc18124757910c24876adc4f8fdba3b446405c))
* **WebAPI:** Filter offline servers in the library scope query ([3143617](https://github.com/Reaparr/Reaparr/commit/31436172872dc448b906f45fe2352287ef540858))
* **WebAPI:** Filter requested torrent hashes before loading tasks ([bb1bd52](https://github.com/Reaparr/Reaparr/commit/bb1bd52a6e334fc591b3811910671c7b800b35d3))
* **WebAPI:** Index requested selections by episode ID ([26d6439](https://github.com/Reaparr/Reaparr/commit/26d6439233fbf810a256984b1c1f17c4beed7b20))
* **Web-UI:** Install only the CLI for retained source maps ([5c64d0c](https://github.com/Reaparr/Reaparr/commit/5c64d0c5e7050bb3862273d27f5a67d3b79e06d8))
* **WebAPI:** Limit download queue reads to eligible branches ([0988786](https://github.com/Reaparr/Reaparr/commit/0988786134522c72bda661f61d5cda3c56e93363))
* **WebAPI:** Optimize download task key and type lookups ([e7dacbf](https://github.com/Reaparr/Reaparr/commit/e7dacbf5a45d2df79cd608359398b96b510678e7))
* **Web-UI:** Optimize downloads table selection and layout stability ([91349b5](https://github.com/Reaparr/Reaparr/commit/91349b5e4b7b432ee75a8777601aee8303963d31))
* **WebAPI:** Optimize music comparison state projection queries ([7e1686d](https://github.com/Reaparr/Reaparr/commit/7e1686dc4aea788913d71e038b218ffdf0a15bfa))
* **WebAPI:** Pool the resumable move copy buffer ([91ec89f](https://github.com/Reaparr/Reaparr/commit/91ec89fc281b03d5bf90ff45535f28667d9c672d))
* **Web-UI:** Preload visible photos for fullscreen viewing ([a862057](https://github.com/Reaparr/Reaparr/commit/a8620578cf9d629fc46f9f5e155e356159681517))
* **WebAPI:** Preserve the Docker restore cache across build dates ([8ea4d37](https://github.com/Reaparr/Reaparr/commit/8ea4d3758bfae27ba42049ed0a8516868c72d6b4))
* **WebAPI:** Project visible library IDs for episode validation ([cb4dd50](https://github.com/Reaparr/Reaparr/commit/cb4dd5095bad62600538bd176959ad7f3f3e8cc0))
* **WebAPI:** Reduce download progress publication latency ([166703b](https://github.com/Reaparr/Reaparr/commit/166703be0bb38945da0005ca69f63591d9e8e93d))
* **WebAPI:** Reduce test fixture startup and logging overhead ([98e9b4e](https://github.com/Reaparr/Reaparr/commit/98e9b4e8ef45bf50174e0f17c44bd394b999f088))
* **WebAPI:** Remove unused media detail connection lookups ([ad78645](https://github.com/Reaparr/Reaparr/commit/ad78645eb7075fed5b38070d4fba0c9c3fd89b89))
* **WebAPI:** Remove unused media detail connection reads ([0db41d2](https://github.com/Reaparr/Reaparr/commit/0db41d2050f75a7fe801f6175b673a258637c223))
* **WebAPI:** Return the saved folder without reloading it ([5157335](https://github.com/Reaparr/Reaparr/commit/5157335c45d503a5d20f5c2a66a02032e0987ab7))
* **WebAPI:** Reuse captured executing download payloads ([343b020](https://github.com/Reaparr/Reaparr/commit/343b020652f1fe680289c3c6f1a584f6d6be8bbd))
* **WebAPI:** Reuse persisted photo totals and consolidate aggregates ([8f18713](https://github.com/Reaparr/Reaparr/commit/8f18713a64ef0b42332c9b0d4189b8631569f8c3))
* **WebAPI:** Reuse preloaded server connections for selection ([e07c9e6](https://github.com/Reaparr/Reaparr/commit/e07c9e60f2b55f42911754cb5b4620b48f2d7a1d))
* **Web-UI:** Reuse sorted folder rows in the active tab ([2b1a601](https://github.com/Reaparr/Reaparr/commit/2b1a60188ae90ed17bd2a706eff55262f7e79bb9))
* **Web-UI:** Reuse the updated library after toggling availability ([d6efd11](https://github.com/Reaparr/Reaparr/commit/d6efd119608c1dd145292133f07f1b786881e4fd))
* **WebAPI:** Reuse unchanged music comparison scopes ([e249a8c](https://github.com/Reaparr/Reaparr/commit/e249a8c0347b106c06c304ec198108883248d3b5))
* **WebAPI:** Run InspectCode with four workers ([5aec0aa](https://github.com/Reaparr/Reaparr/commit/5aec0aa04057117e61ec284548dd6ef8075a17c2))
* **WebAPI:** Scope photo download logs to the requested subtree ([22b4e91](https://github.com/Reaparr/Reaparr/commit/22b4e91b3f2697f3c2b8511578c5e4917cb3cf7a))
* **WebAPI:** Select latest access events without sorting each group ([ed84670](https://github.com/Reaparr/Reaparr/commit/ed8467059ebadbbf1c700dfb54ff93c25d0af7bb))
* **Database:** Select the preferred server token in one query ([c1953b2](https://github.com/Reaparr/Reaparr/commit/c1953b201f513c3f16dc91903f5eca1687a800a9))
* **WebAPI:** Skip Qodana scans for frontend and docs changes ([ae14ebd](https://github.com/Reaparr/Reaparr/commit/ae14ebdd2bff364e3ab0d30d2f64db86d274149b))
* **WebAPI:** Skip unchanged media overview writes and stagger hourly rebuilds ([e965276](https://github.com/Reaparr/Reaparr/commit/e96527614f12604257a431136948a692b28cf6d0))
* **WebAPI:** Skip unrelated mount probes for directory lookups ([eb86f57](https://github.com/Reaparr/Reaparr/commit/eb86f5707d161f2cbcde6d8f68d9e95abfbabeae))
* **WebAPI:** Slim media responses and separate comparison sort keys ([31cbb18](https://github.com/Reaparr/Reaparr/commit/31cbb1885119f2d760f70264530e87e514cbc7c9)), closes [#613](https://github.com/Reaparr/Reaparr/issues/613)
* **Web-UI:** Split Cypress specs across CI runners ([ad64033](https://github.com/Reaparr/Reaparr/commit/ad640337fb2401ab0a7e81e9b50ab663ede5cde9))
* **FileSystem:** Stop directory readability probes after the first entry ([3cffb6a](https://github.com/Reaparr/Reaparr/commit/3cffb6acb26851aec33917691791cf9ef02e1d4f))
* **WebAPI:** Stream movie and TV navigation rows ([81930c3](https://github.com/Reaparr/Reaparr/commit/81930c3afeb1911bb637adf27ab2b6a6d7330462))
* **Web-UI:** Supersede stale library queue snapshots ([14f9957](https://github.com/Reaparr/Reaparr/commit/14f99572436902fa66f5afe8b71e45eb94f3c310)), closes [#3](https://github.com/Reaparr/Reaparr/issues/3)
* **Web-UI:** Suspend download log polling while the tab is hidden ([aa60248](https://github.com/Reaparr/Reaparr/commit/aa60248ba3b2ca4fc31d9ffc0a050c5cd1d669be))


### Reverts

* Revert "build(WebAPI): Upgrade Quartz schema with new execution history and job status tables" ([79663db](https://github.com/Reaparr/Reaparr/commit/79663db0e9b2f15ee236252698cc05f5ef8a4e98))


### BREAKING CHANGES

* **WebAPI:** Reaparr graduates from pre-1.0 development to its first stable major release.

# [0.41.0-dev.13](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.12...v0.41.0-dev.13) (2026-12-17)


### Bug Fixes

* **WebAPI:** Await Quartz initialization before querying jobs or registering listeners ([84772d6](https://github.com/Reaparr/Reaparr/commit/84772d6ff028717c318775044e13409d4f5be8a5))
* **WebAPI:** Complete ValidatePlexToken integration test subscription contract and JSON options ([dad33e9](https://github.com/Reaparr/Reaparr/commit/dad33e98f396273ce93a4b0fababbf9ff08690d9))
* **WebAPI:** Handle missing server access without thumbnail error floods ([42102db](https://github.com/Reaparr/Reaparr/commit/42102db1aa7e08a4c9b028db6dfa789c3a1e661d))
* **WebAPI:** Initialize required subscription fields in unauthorized responses and test fixtures ([a9cbfb2](https://github.com/Reaparr/Reaparr/commit/a9cbfb2f8d204858ea10869dc6cf218e1a44402e))
* **WebAPI:** Log SignalR client heartbeat timeouts at debug level ([075cc21](https://github.com/Reaparr/Reaparr/commit/075cc2183309547c3c4f366f4f9b6ea6f2255789))
* **WebAPI:** Preserve local media when Plex returns incomplete library pages ([acc1c78](https://github.com/Reaparr/Reaparr/commit/acc1c782b7d0e36c7d00e98474fd824b562912a9))
* **WebAPI:** Preserve original filenames when DASH copies both video and audio ([dde0f1a](https://github.com/Reaparr/Reaparr/commit/dde0f1ad4607e96b75a9ccbb9911b0ad38006ac6))
* **Web-UI:** Provide plexLibraryId in MediaPoster access test fixture ([74138a9](https://github.com/Reaparr/Reaparr/commit/74138a9961f2189b2c351685c0761c19c1cd5dfd))
* **Web-UI:** Recover from stale lazy imports once per build ([34180fb](https://github.com/Reaparr/Reaparr/commit/34180fb115e0c5bb4927cfb9f294b59bc5e56f79))
* **Web-UI:** Register i18n plugin in MediaTypeIconsDebug unit test ([287b1d9](https://github.com/Reaparr/Reaparr/commit/287b1d9f8a4ee6df94dfbd61f3edda24db354e25))
* **WebAPI:** Resolve InspectCode naming, qualifier, and redundant cast warnings ([fb859f2](https://github.com/Reaparr/Reaparr/commit/fb859f203273f514edecb1fcf849d757c2747b38))
* **Web-UI:** Skip desktop messages when the Photino bridge is unavailable ([a3fe4e0](https://github.com/Reaparr/Reaparr/commit/a3fe4e01325019326719e154980664cada8f46cb))
* **Web-UI:** Skip thumbnail requests until server access returns ([17381c1](https://github.com/Reaparr/Reaparr/commit/17381c1905aef381076eb6198dee247180f0a4f1))
* **Web-UI:** Split chunk-recovery router hooks to satisfy ESLint ([9036fa4](https://github.com/Reaparr/Reaparr/commit/9036fa4a89ec0e1deaab65370cbd153a6b272b23))
* **WebAPI:** Stop automatic retries and duplicate logging for rejected DASH streams ([446fef9](https://github.com/Reaparr/Reaparr/commit/446fef995fa5081be2411857a2cf9fe8bd9035d3))
* **WebAPI:** Upgrade OpenPlexApi to 0.4.1-preview and handle omitted network flags ([3cbc638](https://github.com/Reaparr/Reaparr/commit/3cbc6389965b6b1ca2bdb1049cd42dbb6b620ba3))
* **WebAPI:** Upgrade OpenPlexApi to 0.4.2-preview to accept inherited title flags ([2afcfa1](https://github.com/Reaparr/Reaparr/commit/2afcfa10ad16d2b5d8ba1c8e7c0442d71e45ed54))
* **WebAPI:** Use DASH manifest quality for filenames and report Plex stream decisions accurately ([96992c6](https://github.com/Reaparr/Reaparr/commit/96992c62796503b11bf34c50d387355e6e6dc129))


### Features

* **Web-UI:** Add library sync countdown and media type tooltips ([4ced531](https://github.com/Reaparr/Reaparr/commit/4ced531efb12d7e9b6c6f5d497eecb9a5bc46a29))
* **Web-UI:** Explain Plex pass requirements and offer download retry ([33c1ede](https://github.com/Reaparr/Reaparr/commit/33c1ede7fa893b77def974ab479a2769fa0a738e))
* **WebAPI:** Include Plex Pass and Remote Watch Pass details in account responses ([8a70c24](https://github.com/Reaparr/Reaparr/commit/8a70c24d5f6e67061a5e897c8a085dbeba4e856d))
* **WebAPI:** Report Plex pass requirements as a distinct download status ([3312033](https://github.com/Reaparr/Reaparr/commit/33120338ebd438c20e5ab0b15fbea9bd02e9dff8))
* **Web-UI:** Show Plex subscription badges and clarify token validation dialogs ([98631e8](https://github.com/Reaparr/Reaparr/commit/98631e8d92ed5abdfbe8e07e8b4e911cd27f0023))

# [0.41.0-dev.12](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.11...v0.41.0-dev.12) (2026-12-15)


### Bug Fixes

* **WebUI:** Added the missing library types to the statistics overview ([2b7afde](https://github.com/Reaparr/Reaparr/commit/2b7afdefeb9e3426531481cbfc1908e3bc2359c3))
* **WebAPI:** Address Plex review findings and vulnerable dependencies ([e9d9ef8](https://github.com/Reaparr/Reaparr/commit/e9d9ef820c758184e55258797968dfd85137918b))
* **WebAPI:** Align direct download targets and preserve legacy resume paths ([d677e90](https://github.com/Reaparr/Reaparr/commit/d677e902e829b659cb5a726022ac09b15b4083b9))
* **WebAPI:** Allow zero-byte download directory validation ([1e6903c](https://github.com/Reaparr/Reaparr/commit/1e6903c05fad659016e8e3ceb5bd49aeef1366f1))
* **Web-UI:** Apply deferred visibility changes when library reads resume ([7efb4e9](https://github.com/Reaparr/Reaparr/commit/7efb4e92926c5c2d882d8914d920bb8012a5e43e))
* **WebAPI:** Avoid logging propagated library sync failures repeatedly ([12a1012](https://github.com/Reaparr/Reaparr/commit/12a1012db42e4c49634c047207a2714f12fb10c2))
* **WebAPI:** Avoid repeating delivered update alerts ([e2aa9eb](https://github.com/Reaparr/Reaparr/commit/e2aa9eb8f11f15a201152f1bc949ad19582913a5))
* **Web-UI:** Bind photo viewer actions to the displayed slide ([571b32d](https://github.com/Reaparr/Reaparr/commit/571b32d144c803fd0da496d8824bc2e097f17c68))
* **WebAPI:** Bind token validation writes to saved credentials ([592b215](https://github.com/Reaparr/Reaparr/commit/592b215a2fbf9aae423d53f9fbeb550726ac7c16))
* **WebAPI:** Clamp download and destination filenames within Windows MAX_PATH ([d54fa8d](https://github.com/Reaparr/Reaparr/commit/d54fa8d5458338587a34e90754fa79fa5e57a0b8))
* **WebAPI:** Clamp download and temp filenames to 255-byte component limit ([ea8dce7](https://github.com/Reaparr/Reaparr/commit/ea8dce78eec94f93f673947c88bd59d2c73aa6ce))
* **Web-UI:** Clarify what removing a Plex account deletes ([2886a2b](https://github.com/Reaparr/Reaparr/commit/2886a2bd13beff07552c205987dc651a8de6eb58))
* **WebAPI:** Classify download lifecycle telemetry ([1b97583](https://github.com/Reaparr/Reaparr/commit/1b9758393ea5c557d1e5e4b9157f18855f021856))
* **WebAPI:** Classify offline Plex transport failures as non-exceptional warnings ([b55eada](https://github.com/Reaparr/Reaparr/commit/b55eada6a9aae3ffd85fc4794b4a8768cbbf5f1e))
* **WebAPI:** Classify transient GitHub release failures as non-exceptional warnings ([15f4822](https://github.com/Reaparr/Reaparr/commit/15f4822ac47fd4601f68246f1e653fae87124d7f))
* **WebAPI:** Clean owned paused partials when deleting TV and music parents ([cf30698](https://github.com/Reaparr/Reaparr/commit/cf3069819fdb347480ad0d5a60aa4a67342d9a32))
* **WebAPI:** Clean up legacy partial downloads without deleting shared files ([3659b69](https://github.com/Reaparr/Reaparr/commit/3659b69b993eb7b9303389109a734e5e38f6239a))
* **WebAPI:** Consume full library refresh requests on successful sync ([2dae55a](https://github.com/Reaparr/Reaparr/commit/2dae55a0b39151454a71589809a836d63131e962))
* **WebAPI:** Continue pausing siblings when a deferred download job has ended ([b44268a](https://github.com/Reaparr/Reaparr/commit/b44268a847e159dcd472f55f81ca30739629c0c5))
* **WebAPI:** Correct migrated Plex CI fixtures and diagnostics ([e007cdf](https://github.com/Reaparr/Reaparr/commit/e007cdf34271aa19bda18d029ab88d82411e0857))
* **WebAPI:** Correct music sync counts and return offline connection diagnostics ([1dc96e8](https://github.com/Reaparr/Reaparr/commit/1dc96e8560b992ec001281105f20b17346fbed62))
* **WebAPI:** Correlate PostHog logs with startup traces, queue work and people ([90caccb](https://github.com/Reaparr/Reaparr/commit/90caccbfae86e64be96dad1932a83e00378b90dd))
* **WebAPI:** Correlate Quartz jobs by firing and make SignalR hubs outbound-only ([dceecef](https://github.com/Reaparr/Reaparr/commit/dceecef0bd11fe83ed00a77e80ee2af92d91c030))
* **WebAPI:** Decouple desktop instance ownership from the startup thread ([a7739a3](https://github.com/Reaparr/Reaparr/commit/a7739a3923eaae281b6a08bf5956fd23b5130e5e))
* **WebAPI:** Discard health checks for replaced Plex URLs ([096119e](https://github.com/Reaparr/Reaparr/commit/096119ee558a925afef72268829922ed0f56af17))
* **WebAPI:** Discard superseded Plex access validation results ([79d660f](https://github.com/Reaparr/Reaparr/commit/79d660f55dddd8914edadf7604a0ffe18f565183))
* **WebAPI:** Explicitly project update notification wire fields ([2b55b05](https://github.com/Reaparr/Reaparr/commit/2b55b057c6b262ae70e08929ca5045ecef4ec56e))
* **Web-UI:** Filter ResizeObserver and Safari autofill noise from PostHog exceptions ([076fb1e](https://github.com/Reaparr/Reaparr/commit/076fb1e8a9b03c44340e232f0e0a4f957cb29569))
* **Web-UI:** Generate desktop frontend assets with the desktop platform ([4519798](https://github.com/Reaparr/Reaparr/commit/451979830b8585f08ca563fdfb764e1ec06d1d37))
* **WebAPI:** Harden Docker startup guards and backup access errors ([4328237](https://github.com/Reaparr/Reaparr/commit/4328237d456268d64b1e3ff5e4ec190b7169a6a4))
* **WebAPI:** Harden Plex library retrieval and preserve caller diagnostics ([7fe1d64](https://github.com/Reaparr/Reaparr/commit/7fe1d64545141de0701af3412f9ee910e52dd417))
* **Web-UI:** Highlight available updates and show accurate release status ([bbac384](https://github.com/Reaparr/Reaparr/commit/bbac384c82159e821e01a9ad946b45c636181224)), closes [#743](https://github.com/Reaparr/Reaparr/issues/743)
* **Web-UI:** Honor confirmation for every requested TV type ([7d11a97](https://github.com/Reaparr/Reaparr/commit/7d11a976debfb443529544f293692c4bd41e2774))
* **WebAPI:** Improve project inspection logic in dev-test and desktop-validate workflows ([23f7c0e](https://github.com/Reaparr/Reaparr/commit/23f7c0ecf24f2f0e6d80c4e2d6f580dabe6a538c))
* **WebAPI:** Keep adaptive Plex paging state local to each fetch ([e84d2b3](https://github.com/Reaparr/Reaparr/commit/e84d2b3ff225f3687d32ba4333a5a404c00e7984))
* **Web-UI:** Keep detailed server statistics readable ([9a33053](https://github.com/Reaparr/Reaparr/commit/9a33053704f6f305d8c5580b676a2e8713ab2931))
* **WebAPI:** Keep direct download probe timeouts retryable ([981fb28](https://github.com/Reaparr/Reaparr/commit/981fb28dad716dfee8eb66ad52892173ca726083))
* **WebAPI:** Keep direct Plex authentication failures out of automatic retries ([c79ca6a](https://github.com/Reaparr/Reaparr/commit/c79ca6adbd53449fabffae7718b538d1da6145f7))
* **Web-UI:** Keep full media refreshes alive across reconnects ([48559fb](https://github.com/Reaparr/Reaparr/commit/48559fb8c6376dfe7f2af3a08e54ad9679579838))
* **WebAPI:** Keep inaccessible sync jobs dormant and resume them when access returns ([915b4d5](https://github.com/Reaparr/Reaparr/commit/915b4d5e5c682d87199e10ca91c0c35b24555a60))
* **Web-UI:** Keep release selection and credential save status accurate after refresh ([073992e](https://github.com/Reaparr/Reaparr/commit/073992ef8b5d50f6bff7c666a1e1528a06120f57))
* **WebAPI:** Keep the Git revision out of the informational version ([16e86b1](https://github.com/Reaparr/Reaparr/commit/16e86b1833f6cc1d4605fd90a1495f6903c39679))
* **WebAPI:** Keep unfinished episodes when clearing completed downloads ([197d13e](https://github.com/Reaparr/Reaparr/commit/197d13eeec1d206c169b8d0e01897d43bc5a9568))
* **Web-UI:** Leave automatic movie and episode version selection to the server ([1d24d22](https://github.com/Reaparr/Reaparr/commit/1d24d22f6ba9a012c18564e0f1c1d7d73161b321))
* **Web-UI:** Limit TV comparison downloads to selected episodes ([850bd0e](https://github.com/Reaparr/Reaparr/commit/850bd0e85e60120483216609f510c2394a60c68a))
* **WebAPI:** Log notification delivery failures at verbose level ([1174862](https://github.com/Reaparr/Reaparr/commit/11748625da8efdd3f853154a2ec25d82932f19f4))
* **WebAPI:** Log successful header authentication at verbose level ([17f7a0b](https://github.com/Reaparr/Reaparr/commit/17f7a0b93075c63e27516a8192271c242b919c0d))
* **WebAPI:** Log unexpected exceptions returned from library refresh commands ([5265f7e](https://github.com/Reaparr/Reaparr/commit/5265f7ecb396a02a6aa36bc59c7a4bf6a8545502))
* **Web-UI:** Mask library names in disabled library warnings ([47e7a1c](https://github.com/Reaparr/Reaparr/commit/47e7a1cb87a7631e0a9bdbe25c9899f708e55a1d))
* **Web-UI:** Match equivalent language identifiers in media filter selections ([b6a476b](https://github.com/Reaparr/Reaparr/commit/b6a476b5b76df7ca30bf8602d6fa697d23b8b292))
* **WebAPI:** Match regional language tags consistently in filters and metadata ([0180b64](https://github.com/Reaparr/Reaparr/commit/0180b64b2d24354272235e5abb298d5392e50ec0))
* **WebAPI:** Match TV download previews to the selected episode parts ([7ce799b](https://github.com/Reaparr/Reaparr/commit/7ce799be454f953f4f421c712174414058bc74d2))
* **WebAPI:** Pause queued sibling downloads before stopping active jobs ([fc329d5](https://github.com/Reaparr/Reaparr/commit/fc329d58c455bbe2ce33732e403d9a9cc428890f))
* **WebAPI:** Preserve cancellations during automatic library sync admission ([8d84f47](https://github.com/Reaparr/Reaparr/commit/8d84f473ca0d377fcc988315d6a6d54cedb4f168))
* **WebAPI:** Preserve completed moves during late download pauses ([b29bbd1](https://github.com/Reaparr/Reaparr/commit/b29bbd1e696068ec79e2286ceb01faac902d9ece))
* **WebAPI:** Preserve notification serialization without positional warnings ([86e4274](https://github.com/Reaparr/Reaparr/commit/86e4274849302281b3082028e895d4096f9b928f))
* **Web-UI:** Preserve only acknowledged writes across concurrent settings reads ([33080c5](https://github.com/Reaparr/Reaparr/commit/33080c57d77607f662244afda97908f96df30f38))
* **Web-UI:** Preserve pending settings and reload media when reconnect changes the query ([3ff4dec](https://github.com/Reaparr/Reaparr/commit/3ff4dec9027d8e6eecf3c709537436d9316d94a1))
* **WebAPI:** Preserve shared photo files and recover partial deletions ([deb91dc](https://github.com/Reaparr/Reaparr/commit/deb91dcc0e13fabcc2274e99d5d482a7ddea31d2))
* **WebAPI:** Preserve text-only exception stacks in PostHog events ([4d4fbda](https://github.com/Reaparr/Reaparr/commit/4d4fbda335553a8c649b9f5397855a84e4ff1e50))
* **Web-UI:** Preserve the active media overview when disabling a library ([17f48ec](https://github.com/Reaparr/Reaparr/commit/17f48ec75ff82df2169eca9bacbff8072b14d241))
* **WebAPI:** Prevent log message fields from overwriting caller metadata ([0b52577](https://github.com/Reaparr/Reaparr/commit/0b52577abd0fba0523fdbbe40776729dd7bb46cc))
* **Web-UI:** Prevent server statistics text wrapping ([6efbd2c](https://github.com/Reaparr/Reaparr/commit/6efbd2cbf90663c7009f22d3620d301d787e575a))
* **Web-UI:** Prevent virtualizer crash during unmount ([6b647c0](https://github.com/Reaparr/Reaparr/commit/6b647c0976751085ee1a8a86bcefaf0e37b3c798))
* **WebAPI:** Publish committed Plex connectivity transitions in order ([d0a6688](https://github.com/Reaparr/Reaparr/commit/d0a66883da7e712899d67109f95be27216450cae))
* **Web-UI:** Rebind persistent dialogs when the session resets ([3e024ad](https://github.com/Reaparr/Reaparr/commit/3e024ada38b6cdae376557e8d656455329b31d6b))
* **WebAPI:** Recheck running jobs after Quartz trigger lookup ([691ba97](https://github.com/Reaparr/Reaparr/commit/691ba97e8534dd3ec6e35b197c3363a6e502d814))
* **Web-UI:** Recover missed library completions and server inspections after reconnect ([9d2dba8](https://github.com/Reaparr/Reaparr/commit/9d2dba84df9e15a85fc4b0445580ed4b4292c350))
* **WebAPI:** Recover missing lyrics languages during incremental music sync ([af8f856](https://github.com/Reaparr/Reaparr/commit/af8f856231d492b1c7656108e79d5917f5aa3fe3))
* **WebAPI:** Recover missing Plex audio identifiers using shared language mappings ([d4a7e84](https://github.com/Reaparr/Reaparr/commit/d4a7e84dd7580fee549bef4f0ab6a6a3d508cd2f))
* **WebAPI:** Recover replaced music tracks on restart and weight download progress by bytes ([6f114fa](https://github.com/Reaparr/Reaparr/commit/6f114fab9b578f63c88b7e064b6462ffe43283be))
* **WebAPI:** Reduce Plex library page size on timeout retries ([8cbe393](https://github.com/Reaparr/Reaparr/commit/8cbe393a02e06a769270b8276de8e4daae7bafa5))
* **WebAPI:** Reduce Plex stream page size after timeouts ([45b7352](https://github.com/Reaparr/Reaparr/commit/45b735282407f9cb70318423f43058e16be4ebec))
* **WebAPI:** Refresh downloads after committed replacements even when restart fails ([9ec818b](https://github.com/Reaparr/Reaparr/commit/9ec818bdb61a6ad5870312c5add40ccf42785096))
* **WebAPI:** Remove generated download instructions from update notes ([e4dca86](https://github.com/Reaparr/Reaparr/commit/e4dca86949ffcf52af821f8258db6e78ce43178a))
* **Web-UI:** Remove lyrics language from the music filter menu ([e90d195](https://github.com/Reaparr/Reaparr/commit/e90d195540b0292209e007f0b0b686eea5c7086a))
* **WebAPI:** Remove redundant HTTP retry outcome summaries ([b33062c](https://github.com/Reaparr/Reaparr/commit/b33062ccc88999a948a313c75c4432e43da43b34))
* **WebAPI:** Repair /Config ownership and block unsafe Docker startup ([f2f27ca](https://github.com/Reaparr/Reaparr/commit/f2f27ca1ae93e6604d638b1ef89cc4174e9dde48))
* **WebAPI:** Report Plex audio languages instead of assuming English in Torznab releases ([7dab070](https://github.com/Reaparr/Reaparr/commit/7dab070cc550b45e82aa928b14ad2ff0361773b1)), closes [#703](https://github.com/Reaparr/Reaparr/issues/703)
* **WebAPI:** Require eligible Plex account access before syncing libraries ([29dc0bb](https://github.com/Reaparr/Reaparr/commit/29dc0bb638923963ee38898a0be3a409594e1035))
* **Web-UI:** Reset media filter menu when reopened ([573374a](https://github.com/Reaparr/Reaparr/commit/573374aef9974c80ebddede1f93d2b68dc4dd59b))
* **Web-UI:** Resolve lint errors in update and background job code ([97a3c01](https://github.com/Reaparr/Reaparr/commit/97a3c01ac732cc995f5bcf4911203ffac228e7a7))
* **WebAPI:** Respect the remaining Windows path budget for temporary files ([f86523e](https://github.com/Reaparr/Reaparr/commit/f86523ef0f8f5b2c7ec39a79c58546ec741fc47a))
* **WebAPI:** Restore scoped Plex retry and timeout behavior ([fd06d41](https://github.com/Reaparr/Reaparr/commit/fd06d41487d74605bb600a9b5c1a10f6a9b0ffbc))
* **WebAPI:** Restrict fixture converter construction ([e27d13e](https://github.com/Reaparr/Reaparr/commit/e27d13e85a5f3afacf92043a2e7aefc745921998))
* **WebAPI:** Resume paused movie and episode parts after the download handoff ([6695d49](https://github.com/Reaparr/Reaparr/commit/6695d496ece3deadef2344a4edb32eb6507b7d33))
* **Web-UI:** Resynchronize background activity on page load and SignalR reconnect ([1ca114a](https://github.com/Reaparr/Reaparr/commit/1ca114a10712703097db4c83d65d7dd19b418ad7)), closes [#691](https://github.com/Reaparr/Reaparr/issues/691)
* **WebAPI:** Retain disabled-library downloads for Stop and preserve key lookup order ([bcea385](https://github.com/Reaparr/Reaparr/commit/bcea38542fafdaf4db63fe44fe0b33a75a6fe84f))
* **WebAPI:** Return failed result for ineligible music comparisons ([4ffbba6](https://github.com/Reaparr/Reaparr/commit/4ffbba66089128b9dfe00394cf654b655e4c090e))
* **Web-UI:** Save download preferences on the first server edit ([9a1ee07](https://github.com/Reaparr/Reaparr/commit/9a1ee078f3cbe7da15fa1de25345b1bf169b5d4f))
* **WebAPI:** Scope movie and other video retention to each selection ([7bc269b](https://github.com/Reaparr/Reaparr/commit/7bc269b9289644de9b53699f1d300dc1cbb66e21))
* **WebAPI:** Scope TV download root reuse to the Plex server ([4b1e6ed](https://github.com/Reaparr/Reaparr/commit/4b1e6ed722b0bfe9ce9de4f8f469e6b3c1c36523))
* **Web-UI:** Show toast notifications when updating Reaparr credentials ([7094779](https://github.com/Reaparr/Reaparr/commit/7094779eae583269f4e35b0567be956bac12268a)), closes [#430](https://github.com/Reaparr/Reaparr/issues/430)
* **WebAPI:** Skip empty seasons before creating TV downloads ([55c595e](https://github.com/Reaparr/Reaparr/commit/55c595ec9dc58fdbc744c6e59e2075380891ce9b))
* **WebAPI:** Skip fully queued seasons when expanding episode downloads ([3fa2e36](https://github.com/Reaparr/Reaparr/commit/3fa2e365079b33a7348f0197da4f6c01bd37f21c))
* **WebAPI:** Skip impossible computed owner paths during download cleanup ([377d7fe](https://github.com/Reaparr/Reaparr/commit/377d7fedc49befe835cb9e295896d814a15b9e3a))
* **WebAPI:** Skip seasonless shows before creating download roots ([6cc59a9](https://github.com/Reaparr/Reaparr/commit/6cc59a9cf821f735cd6a2bbcdc1f8ce7838ba8e0))
* **WebAPI:** Supply scoped language aliases for matching media filter selections ([c5cd365](https://github.com/Reaparr/Reaparr/commit/c5cd365f47f921ce1f808f1ddb9fb0a264d5a256))
* **WebAPI:** Support nested photo albums and folders during library sync ([0ffb9d6](https://github.com/Reaparr/Reaparr/commit/0ffb9d697f680880a478b28705e462bdfaa3acae))
* **Web-UI:** Wait for loaded settings before redirecting to setup ([30bec3c](https://github.com/Reaparr/Reaparr/commit/30bec3c851d97563ff69d3bfd64fa03cd0ad6147))
* **WebAPI:** Widen PlexApiMediaId and PlexApiPartId to 64-bit integers ([7285c67](https://github.com/Reaparr/Reaparr/commit/7285c67fdc88cb4b475d77c19eb66b14e60bab06))


### Features

* **Web-UI:** Add audio and lyrics language filters to music libraries ([e243ca6](https://github.com/Reaparr/Reaparr/commit/e243ca65607cb704b76bfeaf308b7254c5f6bb44))
* **WebAPI:** Add audio and subtitle filters and centralize stream language metadata ([cc5be21](https://github.com/Reaparr/Reaparr/commit/cc5be219907b7e07d88779e10864b64be7750d59))
* **Web-UI:** Add language filters, persistent favorites and on-demand actor loading ([a83da4d](https://github.com/Reaparr/Reaparr/commit/a83da4d976eb4781373f455bcac0c293a25cd8c2)), closes [#589](https://github.com/Reaparr/Reaparr/issues/589)
* **WebAPI:** Enhance media query filters with audio and subtitle language support ([5f3f380](https://github.com/Reaparr/Reaparr/commit/5f3f38030b7723154cda4b7afa1244adc9c92b35))
* **WebAPI:** Filter music by audio and lyrics language ([55dc8dd](https://github.com/Reaparr/Reaparr/commit/55dc8dd7a6ebfedfee2c7f530db212bc7919d4b6))
* **Web-UI:** Stop and delete selected downloads per server table ([c8bc31b](https://github.com/Reaparr/Reaparr/commit/c8bc31bf53f79f75c63a66361e5be4a6e7d4568a)), closes [#594](https://github.com/Reaparr/Reaparr/issues/594)


### Performance Improvements

* **WebAPI:** Batch download deletion retirement and SignalR patches ([ceb5fb8](https://github.com/Reaparr/Reaparr/commit/ceb5fb8f8b29025983e77d1d6a6653ce4e92d1d6))
* **WebAPI:** Batch download task IDs and reuse resolved keys when stopping ([558224c](https://github.com/Reaparr/Reaparr/commit/558224c626abf719a62c459c9b669a7fccd3a50a))
* **WebAPI:** Optimize download task key and type lookups ([e7dacbf](https://github.com/Reaparr/Reaparr/commit/e7dacbf5a45d2df79cd608359398b96b510678e7))
* **Web-UI:** Optimize downloads table selection and layout stability ([91349b5](https://github.com/Reaparr/Reaparr/commit/91349b5e4b7b432ee75a8777601aee8303963d31))
* **WebAPI:** Optimize music comparison state projection queries ([7e1686d](https://github.com/Reaparr/Reaparr/commit/7e1686dc4aea788913d71e038b218ffdf0a15bfa))
* **WebAPI:** Slim media responses and separate comparison sort keys ([31cbb18](https://github.com/Reaparr/Reaparr/commit/31cbb1885119f2d760f70264530e87e514cbc7c9)), closes [#613](https://github.com/Reaparr/Reaparr/issues/613)

# [0.41.0-dev.11](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.10...v0.41.0-dev.11) (2026-12-05)


### Bug Fixes

* **WebAPI:** Address CodeRabbit review findings ([6211c83](https://github.com/Reaparr/Reaparr/commit/6211c83c50632ff10b57568f7cdb592b41dfa47e))
* **WebAPI:** Adjust handling of media refresh to prevent overwriting non-unique rating keys ([0025bb6](https://github.com/Reaparr/Reaparr/commit/0025bb6607d9d325560b30c4bd20d901bfe37d73))
* **WebAPI:** Align tests with updated result contracts ([f741cd5](https://github.com/Reaparr/Reaparr/commit/f741cd59b5b755038ea58322ae0ca5938c840482))
* **WebAPI:** Avoid shadowing connection reconciliation locals ([bd2671c](https://github.com/Reaparr/Reaparr/commit/bd2671c63314f83070505bee5beb2275a60ee431))
* **WebAPI:** Bound SQLite parameters in Plex metadata sync ([eddc54d](https://github.com/Reaparr/Reaparr/commit/eddc54d4a36b4f7271a46026ff5eac0998fcdb8a))
* **WebUI:** Ensure retired libraries are only offered when access overlaps the selected time window ([eb43438](https://github.com/Reaparr/Reaparr/commit/eb434380a4b27b192e7306ebb1f655fde44a1e16))
* **WebAPI:** Fixed timeout exceptions showing up as exceptions even when they are expected ([f4feb15](https://github.com/Reaparr/Reaparr/commit/f4feb15be45eb078c4d0069930a00ef0a460243a))
* **WebAPI:** Generate download notes only when publishing releases ([6b4c3da](https://github.com/Reaparr/Reaparr/commit/6b4c3da291dce602fee7548601c70c69f02821de)), closes [#601](https://github.com/Reaparr/Reaparr/issues/601)
* **WebAPI:** Honor GitHub update check rate limits ([1725f7b](https://github.com/Reaparr/Reaparr/commit/1725f7b4a65344e7da4bced2c783cdffd27ee926))
* **WebAPI:** Make library sync queue admission atomic ([af099f3](https://github.com/Reaparr/Reaparr/commit/af099f3ad5823054c4752dcf8fefc2afed7031b6))
* **WebAPI:** Move connection status persistence to callers ([b0ff30d](https://github.com/Reaparr/Reaparr/commit/b0ff30d1d27753907e96690d7c15bca516c6551e))
* **WebAPI:** Preserve progress when direct downloads are interrupted ([5bf46a2](https://github.com/Reaparr/Reaparr/commit/5bf46a22b88f3543b8af32069fb25fdd8e35c1a2))
* **WebAPI:** Prevent download ETA overflow ([4373275](https://github.com/Reaparr/Reaparr/commit/4373275fcb8c9f6a1235e539f276c0582a02b87e))
* **Web-UI:** Prevent header resize observer feedback ([6536c2b](https://github.com/Reaparr/Reaparr/commit/6536c2b3623c3f93620a70a9e6d94a77e2450085))
* **WebAPI:** Recover from duplicate Plex rating keys ([6d2ea9a](https://github.com/Reaparr/Reaparr/commit/6d2ea9a85b05c5addea3bd0f3e03b549bacb47d7))
* **Web-UI:** Remove shipped telemetry diagnostics and preserve identity ([c2dcf8a](https://github.com/Reaparr/Reaparr/commit/c2dcf8a984275bc4b6782a2812fca044cb3962b1))
* **Web-UI:** Remove unused telemetry translation keys ([4660093](https://github.com/Reaparr/Reaparr/commit/4660093d04ebecf35051ecf66629443ee075336b))
* **WebAPI:** Simplify error handling for SDK and Plex API exceptions ([ed93852](https://github.com/Reaparr/Reaparr/commit/ed938523471fe3f550541fedd1a602d5de961efc))
* **WebAPI:** Treat refused Plex connections as expected failures ([9c0f225](https://github.com/Reaparr/Reaparr/commit/9c0f2256726490ce83f224529c40669ad53f4548))


### Features

* **WebAPI:** Add download tables to GitHub releases ([6a01189](https://github.com/Reaparr/Reaparr/commit/6a011898b25c89fb91d8e36e3a326aded2f67eb3)), closes [#601](https://github.com/Reaparr/Reaparr/issues/601)
* **WebAPI:** Publish startup runtime and build profiles ([5a4ac8a](https://github.com/Reaparr/Reaparr/commit/5a4ac8a140bcf1d2d6d5243e96ab889910bc3fb9))

# [0.41.0-dev.10](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.9...v0.41.0-dev.10) (2026-12-04)


### Bug Fixes

* **WebAPI:** Align storage notifications with folder observations ([342edc9](https://github.com/Reaparr/Reaparr/commit/342edc957d8e2169a41762dee3f9b1b0fa5fc487))
* **Web-UI:** Bind connection test feedback to the tested address ([62727cb](https://github.com/Reaparr/Reaparr/commit/62727cb7a725c9d279dcfa8a488e9f6ebbdc0865))
* **Web-UI:** Bound access history charts to the selected window ([2436ee7](https://github.com/Reaparr/Reaparr/commit/2436ee70b61ffe6a65befd7008a1b06ef656d1df))
* **Web-UI:** Copy selected log entries across filters ([8903af7](https://github.com/Reaparr/Reaparr/commit/8903af7489430233e54e7a15473c44bd997f35b4))
* **Web-UI:** Copy the complete persisted download log ([6df2789](https://github.com/Reaparr/Reaparr/commit/6df27894a9e00fa5b11c2360b9f96ed027916926))
* **Web-UI:** Correct startup splash types ([64acb40](https://github.com/Reaparr/Reaparr/commit/64acb40a797032bc010f07b928a5f12ad9c8e55e))
* **Web-UI:** Disable automatic API error popups ([1589c68](https://github.com/Reaparr/Reaparr/commit/1589c68061a946604e8dd2668fa5b804e685836a))
* **Web-UI:** Discard stale download log reads after deletion ([d51b0d6](https://github.com/Reaparr/Reaparr/commit/d51b0d6dc761d47c86669bd7e06b4ce31ab24400))
* **WebAPI:** Distinguish partial library access refresh failures ([54a75e1](https://github.com/Reaparr/Reaparr/commit/54a75e120629f362954e073b182e2e61291a8198))
* **Web-UI:** Exclude notification credentials from session replay ([49a375d](https://github.com/Reaparr/Reaparr/commit/49a375d3b2a771e8873fda1da3b338f113b2e6f2))
* **Web-UI:** Explain rejected credentials during token generation ([dd2e47a](https://github.com/Reaparr/Reaparr/commit/dd2e47a3618e0334c4528326d303b76158183312))
* **Web-UI:** Honor name masking in the account access report ([c15e357](https://github.com/Reaparr/Reaparr/commit/c15e3573b671497df3863ce45fec639a33718ae8))
* **Web-UI:** Include historical identities in access filters ([4b85104](https://github.com/Reaparr/Reaparr/commit/4b85104f6350558dff19bd0dccf9639101291ad0))
* **Web-UI:** Inherit library destinations during download confirmation ([ff10013](https://github.com/Reaparr/Reaparr/commit/ff10013bd17220d85d52a84dc7af913f41e6f654))
* **WebAPI:** Keep routing after a notification fails ([a5b99a3](https://github.com/Reaparr/Reaparr/commit/a5b99a329481cadd24804857831f9dc6e1125345))
* **Web-UI:** Mask library names in server settings ([1c02c21](https://github.com/Reaparr/Reaparr/commit/1c02c21598f94b1b082759587b3e6a45e0cf6ced))
* **Web-UI:** Merge overlapping download log reads by ID ([4d49c42](https://github.com/Reaparr/Reaparr/commit/4d49c4233bc7d3c3eb1fdc5ff41d99458f501801))
* **WebAPI:** Notify only after the download completion write wins ([ffe2fde](https://github.com/Reaparr/Reaparr/commit/ffe2fdebe5d5bee1a752992dc55267568001111c))
* **Web-UI:** Open movie details from table titles ([bd33696](https://github.com/Reaparr/Reaparr/commit/bd336960e5e6d2c449e084f63e55231a4cf2d98e))
* **WebAPI:** Preserve committed move outcomes ([7d081bf](https://github.com/Reaparr/Reaparr/commit/7d081bf669e2a1cdcbbbbab77d9fb62f2c2f5177))
* **WebAPI:** Preserve download job compatibility after rebase ([7635609](https://github.com/Reaparr/Reaparr/commit/76356092cff4192e394c1053798668e75e96d168))
* **Web-UI:** Preserve library scope in bulk downloads ([74a7b12](https://github.com/Reaparr/Reaparr/commit/74a7b12998cc8d318e9728853f330a25166044c1))
* **Web-UI:** Preserve log exports across tabs and stabilize race tests ([453cfbc](https://github.com/Reaparr/Reaparr/commit/453cfbc3cff1fa855d644dfb28e164a11f2dc3b2))
* **WebAPI:** Preview only the movie version and parts that will be queued ([5edeb50](https://github.com/Reaparr/Reaparr/commit/5edeb504a1e10bfe77637bb78dd8a6b93a069bec))
* **WebAPI:** Record library access loss confirmed by both server inventories ([d04db14](https://github.com/Reaparr/Reaparr/commit/d04db1487a742a1d2ee2b33ed6ea01e1ace745c4))
* **WebAPI:** Reject contradictory empty Plex section responses ([b68a2cb](https://github.com/Reaparr/Reaparr/commit/b68a2cbbb406887ac8117d1a4a1dec3945aa4cdd))
* **WebAPI:** Reject incomplete Plex media inventories ([3ee38d4](https://github.com/Reaparr/Reaparr/commit/3ee38d47c68982786458ec28bc69878036251aa2))
* **WebAPI:** Reject overflowing media overview page offsets ([4838907](https://github.com/Reaparr/Reaparr/commit/483890774c0d58bc7520f3ee3c80cc723331a326))
* **Web-UI:** Remove unused alert and integration translations ([5c70472](https://github.com/Reaparr/Reaparr/commit/5c70472544f8c00caea860fcf9b141026671126c))
* **Web-UI:** Render timestamps in the configured time zone ([17a259c](https://github.com/Reaparr/Reaparr/commit/17a259cd178002abe424cbaed377e518337d6e5b))
* **Web-UI:** Reset the code prompt for each token request ([cffe6a9](https://github.com/Reaparr/Reaparr/commit/cffe6a9600535a667310dd1677e9b3ba10b1ca61))
* **Web-UI:** Resolve integration and frontend lint errors ([2c3a7f9](https://github.com/Reaparr/Reaparr/commit/2c3a7f931ec6659c9a60316791d1e10c708192fb))
* **WebAPI:** Resolve notification inspections and verify paced delivery ([51967c6](https://github.com/Reaparr/Reaparr/commit/51967c660d1e9ef1f21464d18202b372aa219aec))
* **Web-UI:** Restore setup label and align Sonarr card assertions ([1d44da6](https://github.com/Reaparr/Reaparr/commit/1d44da6c931c5a8ef6e390b0166353686ce17179))
* **WebAPI:** Restrict SPA fallback to browser navigation ([676994e](https://github.com/Reaparr/Reaparr/commit/676994ee5d04b50c37568a2ca8d83ea143d84ddf))
* **Web-UI:** Retry loading notification event definitions ([ad9d163](https://github.com/Reaparr/Reaparr/commit/ad9d163ccc2a5da97b2ca7febeb36ab6fae93779))
* **Web-UI:** Return directly opened movie and TV details to the library ([659d98f](https://github.com/Reaparr/Reaparr/commit/659d98f2f38fdaf9b9c93eb7a98c78078e5c4252))
* **Web-UI:** Save server aliases from the editable dialog title ([2f07c83](https://github.com/Reaparr/Reaparr/commit/2f07c83f4d93813a9d1fc1016e3fe6740c185f0a))
* **Web-UI:** Select complete media ranges across pages ([6491823](https://github.com/Reaparr/Reaparr/commit/6491823100d054ccdb4ee808f25b9a2d731f629b))
* **Web-UI:** Select one complete movie version for download ([1d9403f](https://github.com/Reaparr/Reaparr/commit/1d9403f10a711a1f847445662ef54cda21bc59dc))
* **WebAPI:** Track committed revocations and stabilize movie selection ([3094032](https://github.com/Reaparr/Reaparr/commit/3094032db729a13bf92d08811e1f7f5b45b41d60))
* **Web-UI:** Translate notification integration settings ([fdd64dc](https://github.com/Reaparr/Reaparr/commit/fdd64dc99b7aa23e4e0d40dc6bff95380089d925))


### Features

* **Web-UI:** Add forge preview HTML with animated logo and controls ([00d5883](https://github.com/Reaparr/Reaparr/commit/00d5883895d88989b210cb16434a0e415b6abb13))
* **WebUI:** Add notification integration components and tests ([0686512](https://github.com/Reaparr/Reaparr/commit/068651264587f146143aaa170c60c09fcfd81012))
* **WebAPI:** Add notification integration models and endpoints for Apprise and Webhook ([86e3692](https://github.com/Reaparr/Reaparr/commit/86e3692c7ba4ba3aaf73e0b8f14f43671d110f06))
* **WebAPI:** Consolidate notification event categories ([386e293](https://github.com/Reaparr/Reaparr/commit/386e2939a3cd199ad56004cd4e5a7ab3902556a0))
* **Web-UI:** Enhance loading experience with dynamic messages and improved splash screen ([65cf008](https://github.com/Reaparr/Reaparr/commit/65cf00871a02221e509cd245a38c85f0f816d2f2))
* **WebAPI:** Implement notification for Plex account credential rejection ([576db0b](https://github.com/Reaparr/Reaparr/commit/576db0b549c5a823c6e4c2931d7ee0d93d40158f))
* **WebAPI:** Integrate notification tracking for library sync events ([77f48a3](https://github.com/Reaparr/Reaparr/commit/77f48a31a866a03980ab0a152c132de629faa30c))
* **WebAPI:** Notify after discovering a saved Plex server ([e639a14](https://github.com/Reaparr/Reaparr/commit/e639a145fa62d07af9a417ad84d478cad498ade7))
* **Web-UI:** Organize notification types by category ([35774e0](https://github.com/Reaparr/Reaparr/commit/35774e0be4ba9c5b3bb9bde9cc01dfda8eed4fdc))
* **WebAPI:** Publish download notifications from saved status transitions ([2150045](https://github.com/Reaparr/Reaparr/commit/21500458a05cc0db51ecfa912b144977b03810e4))
* **WebAPI:** Recover notification integration and backend changes ([87ec744](https://github.com/Reaparr/Reaparr/commit/87ec744b813fd7fbdc1e5560550c90d57ffc38bc))
* **Web-UI:** Recover notification integration and frontend changes ([2cc7b68](https://github.com/Reaparr/Reaparr/commit/2cc7b68cb8bafd0d543dfecfe57406aa77a63e10))
* **WebAPI:** Restore notification integration backend changes ([f03cf0c](https://github.com/Reaparr/Reaparr/commit/f03cf0c101f7e41688245dff5cf8e3912c15e89f))
* **WebAPI:** Wire instance lifecycle notifications ([17799f6](https://github.com/Reaparr/Reaparr/commit/17799f684a54d5a0b3641b194c0bc164bf663e25))


### Performance Improvements

* **WebAPI:** Bound Torznab RSS release candidates ([e02b5bd](https://github.com/Reaparr/Reaparr/commit/e02b5bdd5d79476d54ad836236e6855847522633))
* **Web-UI:** Install only the CLI for retained source maps ([5c64d0c](https://github.com/Reaparr/Reaparr/commit/5c64d0c5e7050bb3862273d27f5a67d3b79e06d8))
* **WebAPI:** Pool the resumable move copy buffer ([91ec89f](https://github.com/Reaparr/Reaparr/commit/91ec89fc281b03d5bf90ff45535f28667d9c672d))
* **WebAPI:** Scope photo download logs to the requested subtree ([22b4e91](https://github.com/Reaparr/Reaparr/commit/22b4e91b3f2697f3c2b8511578c5e4917cb3cf7a))
* **WebAPI:** Skip Qodana scans for frontend and docs changes ([ae14ebd](https://github.com/Reaparr/Reaparr/commit/ae14ebdd2bff364e3ab0d30d2f64db86d274149b))
* **Web-UI:** Split Cypress specs across CI runners ([ad64033](https://github.com/Reaparr/Reaparr/commit/ad640337fb2401ab0a7e81e9b50ab663ede5cde9))
* **WebAPI:** Stream movie and TV navigation rows ([81930c3](https://github.com/Reaparr/Reaparr/commit/81930c3afeb1911bb637adf27ab2b6a6d7330462))
* **Web-UI:** Suspend download log polling while the tab is hidden ([aa60248](https://github.com/Reaparr/Reaparr/commit/aa60248ba3b2ca4fc31d9ffc0a050c5cd1d669be))

# [0.41.0-dev.9](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.8...v0.41.0-dev.9) (2026-11-30)


### Bug Fixes

* **WebAPI:** Acknowledge inspections that are already scheduled ([45d79f2](https://github.com/Reaparr/Reaparr/commit/45d79f294f917cbe39b13937015a7fc0cab772c5))
* **Web-UI:** Advance active access intervals on chart refresh ([ed54ec6](https://github.com/Reaparr/Reaparr/commit/ed54ec6934d14859d7e67f1abf197569868e4b3a))
* **WebAPI:** Allow Torznab episode searches across seasons ([2d993a7](https://github.com/Reaparr/Reaparr/commit/2d993a7cc1a3b2565f5bdc297a5c41568789afd1))
* **Web-UI:** Cache thumbnails by requested rendition ([e70757c](https://github.com/Reaparr/Reaparr/commit/e70757ca331795e69f90458f05da47e9098cbd4c))
* **Web-UI:** Correct download source title template indentation ([6b4eeba](https://github.com/Reaparr/Reaparr/commit/6b4eebad702de5afe171c0576f6dc8d3fa1faed0))
* **Web-UI:** Disable animated background on mobile ([3c3534b](https://github.com/Reaparr/Reaparr/commit/3c3534b1c2fe5ea0d343e6583142c0a5fb24349d))
* **Web-UI:** Disable desktop download when no update is available ([21cac04](https://github.com/Reaparr/Reaparr/commit/21cac04a7845cc2917b982636b0848fa7a9f94d0))
* **WebAPI:** Explain which assignment prevents folder deletion ([b813076](https://github.com/Reaparr/Reaparr/commit/b813076880d9487f4319a3e77efd0b4fa11d8e48))
* **WebAPI:** Fill missing episodes when queuing an existing show ([b62629b](https://github.com/Reaparr/Reaparr/commit/b62629b92fa5373adeb6132d3fe3b192a190a87e))
* **Web-UI:** Filter library choices by overlapping access intervals ([2fe1a76](https://github.com/Reaparr/Reaparr/commit/2fe1a76d6e1fb783585fb08237d8df74a1a24ff5))
* **Web-UI:** Ignore superseded update check responses ([a5c3b3d](https://github.com/Reaparr/Reaparr/commit/a5c3b3d615dd776dfdc8957dc952410ab3cdb124))
* **Web-UI:** Improve mobile download rows ([dd9a7a4](https://github.com/Reaparr/Reaparr/commit/dd9a7a4330596989a4fa9faa6034ba6f6cf08f80)), closes [#735](https://github.com/Reaparr/Reaparr/issues/735)
* **Web-UI:** Include visible notification count in the bell label ([48112da](https://github.com/Reaparr/Reaparr/commit/48112da07e84d979a6702bce161d4f4c7b48908e))
* **WebAPI:** Keep folder paths available when drives are missing ([3f5b8de](https://github.com/Reaparr/Reaparr/commit/3f5b8de0a88e6efc352136ef29c731dd6cd2e24b))
* **WebAPI:** Log folder capacity lookup failures ([086f43e](https://github.com/Reaparr/Reaparr/commit/086f43edde4740c24b76d671db4044a3805d3856))
* **Web-UI:** Preserve generic dialog payload typing ([b5a54db](https://github.com/Reaparr/Reaparr/commit/b5a54db545341288371c3cd05c29f832b939544b))
* **WebAPI:** Preserve selected TV episode downloads ([ae64886](https://github.com/Reaparr/Reaparr/commit/ae648860bdc059b935ba83f1adccff0952fde3d6))
* **WebAPI:** Preserve TV download placement per selection ([291098b](https://github.com/Reaparr/Reaparr/commit/291098b5f1668f3c297b827285e269f343e2115d))
* **Web-UI:** Prevent overlapping edits to the same folder ([cb281da](https://github.com/Reaparr/Reaparr/commit/cb281da06e03a875311381d2823ba50cbb55f778))
* **WebAPI:** Protect frontend inputs during desktop publish ([2d723ea](https://github.com/Reaparr/Reaparr/commit/2d723ea134963cc7fcaef7885b04b6a487cdc871))
* **Web-UI:** Refresh mounted posters when artwork changes ([44ac771](https://github.com/Reaparr/Reaparr/commit/44ac771913a1f1b708cc6e825f30a321cd651237))
* **WebAPI:** Register command validators in shared application startup ([587729f](https://github.com/Reaparr/Reaparr/commit/587729f4a04f8e7e87e7811f2e02c6837867dd87))
* **WebAPI:** Reject missing prebuilt frontend inputs before publishing ([083bd01](https://github.com/Reaparr/Reaparr/commit/083bd0140163e466d5cab16b891db64b32990851))
* **WebAPI:** Reject unsupported integration batches before queue creation ([ba1c8db](https://github.com/Reaparr/Reaparr/commit/ba1c8db58f2f50e053d841a28a5cdf94e2ab1dbf))
* **Web-UI:** Release thumbnail object URLs on session reset ([5e655cc](https://github.com/Reaparr/Reaparr/commit/5e655cc19b15c56c954a5b23eab14840b3d68f0e))
* **Web-UI:** Remove the persisted legacy release version ([4ecc172](https://github.com/Reaparr/Reaparr/commit/4ecc172e163996d8ad6ef53aad1dcf7b3cfb7a53))
* **Web-UI:** Replay only the current setup readiness state ([69f7a18](https://github.com/Reaparr/Reaparr/commit/69f7a18a11e8eb3d6e01b9725370ec99c6d5a7ae))
* **WebAPI:** Resolve folder capacity InspectCode warnings ([b993ab6](https://github.com/Reaparr/Reaparr/commit/b993ab68626dea859542cc86543ab12c6c3f2e47))
* **Web-UI:** Resolve frontend lint failures ([95731a5](https://github.com/Reaparr/Reaparr/commit/95731a52d242a0fb14b9d2ccf765171c76292d0b))
* **WebAPI:** Resolve the current Plex connection for image requests ([76f89db](https://github.com/Reaparr/Reaparr/commit/76f89db346aa1bd5871057fff2aa40eb7dfae2b8))
* **Web-UI:** Restore PostHog App version telemetry ([71b9fe1](https://github.com/Reaparr/Reaparr/commit/71b9fe167b182eef43148995c9f7c3d8f0786490))
* **WebAPI:** Scope header authentication services to each request ([30b8382](https://github.com/Reaparr/Reaparr/commit/30b838266b9851f0e7f38d72747f32e723dd0292))
* **WebAPI:** Skip empty episode expansion ([33b1ef9](https://github.com/Reaparr/Reaparr/commit/33b1ef9a53f3aed2650b97d61cc463ebf33f01f7))
* **WebAPI:** Skip empty library sync after server inspection ([7ca4cf9](https://github.com/Reaparr/Reaparr/commit/7ca4cf9989d65f2a87d3f30105f41aa302e07ef3))
* **Web-UI:** Suppress connectivity error popups ([b850478](https://github.com/Reaparr/Reaparr/commit/b8504783587f71659208013f7fa6259f9f706bf3))
* **WebAPI:** Use installation egress for PostHog GeoIP ([767ed15](https://github.com/Reaparr/Reaparr/commit/767ed15371e61a1ad80383f1bd0141bfc23a4bb7))


### Features

* **WebAPI:** Add build date to application metadata ([055e36c](https://github.com/Reaparr/Reaparr/commit/055e36c2929f9b2b0a8ef08401ba8cf438dbf24e))
* **Web-UI:** Link download titles to source media ([17678f4](https://github.com/Reaparr/Reaparr/commit/17678f43df5663d62ed1f292107cc94425be0258))
* **Web-UI:** Show folder path storage capacity ([8ce460e](https://github.com/Reaparr/Reaparr/commit/8ce460ead94c80f4dbdeac653a591d08fd3b1bfa))


### Performance Improvements

* **WebAPI:** Aggregate scoped library counters in SQLite ([4e2760a](https://github.com/Reaparr/Reaparr/commit/4e2760acf0113295ef8d2eeca615aaefc55aa159))
* **WebAPI:** Batch existing artist task lookups ([09c5e6b](https://github.com/Reaparr/Reaparr/commit/09c5e6b9647f0ffb25a5a7edd18742ec9bbead10))
* **WebAPI:** Batch library title lookups for revoked access ([e08812b](https://github.com/Reaparr/Reaparr/commit/e08812bc1aaf1f3f3325629282b7bc2e3c844cee))
* **Web-UI:** Cancel abandoned thumbnail transfers ([d0844db](https://github.com/Reaparr/Reaparr/commit/d0844dbad65c8d6b4f7f0352c8a337e10600b2a8))
* **WebAPI:** Count and sum matching movies in one query ([866ebbe](https://github.com/Reaparr/Reaparr/commit/866ebbe6c3c60a0d5bce38b554a5d7c799907cb7))
* **WebAPI:** Deduplicate library history keys before loading them ([e509418](https://github.com/Reaparr/Reaparr/commit/e509418e78a0cbb170fb8a9a51e62a129661fb2f))
* **WebAPI:** Derive queue targets directly from requested servers ([da37f82](https://github.com/Reaparr/Reaparr/commit/da37f82a8b8d1983e2d1aea7464a9c5eae457dd5))
* **WebAPI:** Filter offline servers in the library scope query ([3143617](https://github.com/Reaparr/Reaparr/commit/31436172872dc448b906f45fe2352287ef540858))
* **WebAPI:** Index requested selections by episode ID ([26d6439](https://github.com/Reaparr/Reaparr/commit/26d6439233fbf810a256984b1c1f17c4beed7b20))
* **WebAPI:** Preserve the Docker restore cache across build dates ([8ea4d37](https://github.com/Reaparr/Reaparr/commit/8ea4d3758bfae27ba42049ed0a8516868c72d6b4))
* **WebAPI:** Project visible library IDs for episode validation ([cb4dd50](https://github.com/Reaparr/Reaparr/commit/cb4dd5095bad62600538bd176959ad7f3f3e8cc0))
* **WebAPI:** Return the saved folder without reloading it ([5157335](https://github.com/Reaparr/Reaparr/commit/5157335c45d503a5d20f5c2a66a02032e0987ab7))
* **Web-UI:** Reuse sorted folder rows in the active tab ([2b1a601](https://github.com/Reaparr/Reaparr/commit/2b1a60188ae90ed17bd2a706eff55262f7e79bb9))
* **Web-UI:** Reuse the updated library after toggling availability ([d6efd11](https://github.com/Reaparr/Reaparr/commit/d6efd119608c1dd145292133f07f1b786881e4fd))
* **WebAPI:** Select latest access events without sorting each group ([ed84670](https://github.com/Reaparr/Reaparr/commit/ed8467059ebadbbf1c700dfb54ff93c25d0af7bb))
* **Database:** Select the preferred server token in one query ([c1953b2](https://github.com/Reaparr/Reaparr/commit/c1953b201f513c3f16dc91903f5eca1687a800a9))
* **FileSystem:** Stop directory readability probes after the first entry ([3cffb6a](https://github.com/Reaparr/Reaparr/commit/3cffb6acb26851aec33917691791cf9ef02e1d4f))

# [0.41.0-dev.8](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.7...v0.41.0-dev.8) (2026-11-28)


### Bug Fixes

* **Web-UI:** Restore PrimeVue dark mode selector ([eba44b0](https://github.com/Reaparr/Reaparr/commit/eba44b06718451ec1f852ebf707c6e0d50243c05))

# [0.41.0-dev.7](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.6...v0.41.0-dev.7) (2026-11-28)


### Bug Fixes

* **WebAPI:** Advance downloads when the move queue check fails ([6194359](https://github.com/Reaparr/Reaparr/commit/61943596af0cf8a9216a26828bc924ec925c75d7))
* **WebAPI:** Allow forced refresh of TV libraries with duplicate rating keys ([97647ef](https://github.com/Reaparr/Reaparr/commit/97647ef20fad28f062de373dc7d29bc9b98d3c74))
* **WebAPI:** Allow queue progression after a download enters the move phase ([1756f69](https://github.com/Reaparr/Reaparr/commit/1756f6945d77b0610ab72df39c8ddee282fe0388))
* **WebAPI:** Avoid InspectCode stalls on large title collections ([#726](https://github.com/Reaparr/Reaparr/issues/726)) ([4fe3e9f](https://github.com/Reaparr/Reaparr/commit/4fe3e9fd9d242d037913ad73f33adaf125ddf25b))
* **WebAPI:** Avoid InspectCode stalls on large title collections ([3ab599c](https://github.com/Reaparr/Reaparr/commit/3ab599cce998206b692dd30a02b6697ae2418db2))
* **WebAPI:** Block disabling sources with unfinished downloads ([a69075b](https://github.com/Reaparr/Reaparr/commit/a69075b6e272bb7e28478fd29e25d52ab8f15949))
* **Web-UI:** Bound media prefetch to the last result page ([1c57ada](https://github.com/Reaparr/Reaparr/commit/1c57adaf50696ff9cd1d6e4dfb844b9ba4a431ec))
* **WebAPI:** Cancel library syncs after access loss ([8fd0753](https://github.com/Reaparr/Reaparr/commit/8fd0753f62ee6bc7b0943c4256cb28cf429a65de))
* **Web-UI:** Cap the animated background rendering resolution ([09973c3](https://github.com/Reaparr/Reaparr/commit/09973c39b8884a0618190542e8a631701a3219c1))
* **Web-UI:** Capture replay images without changing Blob caching ([7c733d4](https://github.com/Reaparr/Reaparr/commit/7c733d4b4057edeab65c40562cec146c677d94a7))
* **WebAPI:** Clean up failed integration fixture creation ([f3358ed](https://github.com/Reaparr/Reaparr/commit/f3358ed282a87208e6a383499cba65128ad2b576))
* **WebAPI:** Complete revocation bookkeeping when sync cancellation fails ([5fbeaac](https://github.com/Reaparr/Reaparr/commit/5fbeaac9c36033c85c5162d9273d465725a325cf))
* **Web-UI:** Correct generated API types and directory browser tests ([771de77](https://github.com/Reaparr/Reaparr/commit/771de7703bc3631e9b1ecfef5986d589c713ea7e))
* **Web-UI:** Correct notification drawer layout and dismissal ([0c958e8](https://github.com/Reaparr/Reaparr/commit/0c958e8b9cbb1d97922fdbbacf27d15ed8148311))
* **Web-UI:** Cover the viewport with the sign-in background ([f37ebcf](https://github.com/Reaparr/Reaparr/commit/f37ebcfa970ebf6d2a786954314997fb65252c44))
* **WebAPI:** Disable terminal execution for Docker build script ([2f35e96](https://github.com/Reaparr/Reaparr/commit/2f35e963d5b605a99dc7022ad3746133c5c36059))
* **WebAPI:** Dispose application host on returning lifecycle paths ([6c92be6](https://github.com/Reaparr/Reaparr/commit/6c92be6b941ffa04089abdc323d792727ce6004f))
* **WebAPI:** Dispose fixture-owned unit test database contexts ([7962118](https://github.com/Reaparr/Reaparr/commit/796211884fc0994be4b436346fa6ab5ffa6c962a))
* **Web-UI:** Dispose scroll commands when the media table unmounts ([9d5e6fb](https://github.com/Reaparr/Reaparr/commit/9d5e6fbbb55c5d5c2b282c53ec036e910dab866e))
* **Web-UI:** Enforce dark-only application themes ([b7d9d95](https://github.com/Reaparr/Reaparr/commit/b7d9d9518605b0896e22fc5d65565718311bd4d9))
* **WebAPI:** Ensure fresh instance of BulkConfig for concurrent inserts ([8574cb3](https://github.com/Reaparr/Reaparr/commit/8574cb31b94bcf6ef0a285ec5eaf9077055a2ceb))
* **WebAPI:** Gate and parallelize InspectCode ([86ea7de](https://github.com/Reaparr/Reaparr/commit/86ea7de382220bfb9190f20e1a0b2fa0e31ccce9))
* **WebAPI:** Gate and parallelize InspectCode ([f1cbe85](https://github.com/Reaparr/Reaparr/commit/f1cbe850fc604f4c19909293641a063a61206903))
* **Web-UI:** Gate network notices on debug mode ([a4cae65](https://github.com/Reaparr/Reaparr/commit/a4cae6572cf3067884c0138b22c395ea885fbc7e))
* **Web-UI:** Guard background resize after renderer disposal ([f34c99e](https://github.com/Reaparr/Reaparr/commit/f34c99e78ef6620141584e982f20c3b6fc454a00))
* **WebAPI:** Isolate library faker configuration between tests ([be391f7](https://github.com/Reaparr/Reaparr/commit/be391f762d9747dc2b69f7da91e964b1a4e34f7d))
* **WebAPI:** Keep download journey logs in lifecycle order ([ad65c8f](https://github.com/Reaparr/Reaparr/commit/ad65c8fbebd70759ab378291b2a3a041096c4d0a))
* **Web-UI:** Keep queued cancel action aligned right ([f738a4b](https://github.com/Reaparr/Reaparr/commit/f738a4b643bd28c8291df643fc56bcdd11481939))
* **WebAPI:** Persist buffered progress before download finishes ([951c22a](https://github.com/Reaparr/Reaparr/commit/951c22a2e4c75363de2f7feb22107425fcc473b4))
* **Web-UI:** Place inaccessible banner above media ([2b7482d](https://github.com/Reaparr/Reaparr/commit/2b7482d658e980fe4e32c1e28c9b9a4247ff3ad5))
* **Web-UI:** Preserve connection check activity without server IDs ([f9d53d9](https://github.com/Reaparr/Reaparr/commit/f9d53d98e16dd61236fa5166f089149798d68b24))
* **WebAPI:** Preserve persisted root membership in empty media selections ([afa13cf](https://github.com/Reaparr/Reaparr/commit/afa13cf1c5c70b0fcb723c6a50246cd71a179edc))
* **WebAPI:** Preserve stored comparisons and detect TV quality upgrades ([e10fd84](https://github.com/Reaparr/Reaparr/commit/e10fd842ab7549f98d97165ccd9ffaf60e591eb6))
* **WebAPI:** Preserve the desktop SDK root during Velopack setup ([3f9a885](https://github.com/Reaparr/Reaparr/commit/3f9a885640a11915d0bf7b0baf7bb4e2d0fa049b))
* **Web-UI:** Preserve unrelated library queue snapshot updates ([03e03aa](https://github.com/Reaparr/Reaparr/commit/03e03aa0fd49a73573a17343a955d1b7fb7c8de5))
* **Web-UI:** Prevent stale library sync snapshots from overwriting state ([cb72ef6](https://github.com/Reaparr/Reaparr/commit/cb72ef6f83ef78fd36a601a1ffff06c0ece2d9e8))
* **WebAPI:** Read watchdog attempt from the runner environment ([da83413](https://github.com/Reaparr/Reaparr/commit/da834131f0277e4bdb18d47b33d9a3542289cc4d))
* **Web-UI:** Redact hash-route credentials and exercise masking probe ([c5d2f50](https://github.com/Reaparr/Reaparr/commit/c5d2f50b3425b8846668ed0eb5aef67a7bc8ba70))
* **Web-UI:** Remove library sync rows after cancellation ([45c82a2](https://github.com/Reaparr/Reaparr/commit/45c82a2b8cd7ee5570d1aab6ff0dfeb17592178c))
* **Web-UI:** Resolve frontend lint errors ([109bdfe](https://github.com/Reaparr/Reaparr/commit/109bdfe198d7552c13d05218f7384e8bd0441001))
* **WebAPI:** Resolve the runnable image manifest before Unraid update ([a07ea2a](https://github.com/Reaparr/Reaparr/commit/a07ea2aaa20be0c645dbabda9e2025785a647cfc))
* **WebAPI:** Resolve warnings and require clean InspectCode ([fdb62fd](https://github.com/Reaparr/Reaparr/commit/fdb62fdb1f9aed160677cad72dc07392cc3e09bb))
* **Web-UI:** Restore overview state when returning from details ([18bf700](https://github.com/Reaparr/Reaparr/commit/18bf70036911ba5b4fc0e63a6922cca216459c6c))
* **Web-UI:** Restore scroll once in the active overview view ([8060a01](https://github.com/Reaparr/Reaparr/commit/8060a0120e77b8defa39a3302d56e697572f17a4))
* **WebAPI:** Retry storage failures and expose download recovery actions ([dcef1df](https://github.com/Reaparr/Reaparr/commit/dcef1dfe99d060abf500388388286964a85a6fdc))
* **WebAPI:** Retry transient library sync scheduling failures ([df8180f](https://github.com/Reaparr/Reaparr/commit/df8180fa8cb3605246b6281921267eb022f0c39c))
* **WebAPI:** Round progress percentages in decimal ([65f21b5](https://github.com/Reaparr/Reaparr/commit/65f21b5041de9286671e3f75e577ca1794d80940))
* **Web-UI:** Route PostHog browser events through first-party aliases ([a90ac5b](https://github.com/Reaparr/Reaparr/commit/a90ac5b7dda1c365739ce934c6f6d2771b5720af))
* **WebAPI:** Scope pipeline watchdog to the current run attempt ([33f818c](https://github.com/Reaparr/Reaparr/commit/33f818cd64452a749664bcab5429426a1f12e702))
* **Web-UI:** Separate download schedule speed zones ([6dc139c](https://github.com/Reaparr/Reaparr/commit/6dc139ceae49161754df4a926f8f23988001109b))
* **Web-UI:** Show download recovery controls and prune empty branches ([2bf5bde](https://github.com/Reaparr/Reaparr/commit/2bf5bde6c0410fd1efe819e519918022c4686f0f))
* **Web-UI:** Show rejected source availability changes ([acafa1e](https://github.com/Reaparr/Reaparr/commit/acafa1e1601c000deb326c6803ecf835deda66df))
* **WebAPI:** Update DownloadTaskUpdates to ensure an update happens ever 1 second ([b18e000](https://github.com/Reaparr/Reaparr/commit/b18e000d4b4c4906f95947b57193cf39503113ab))
* **Web-UI:** Use compact cancel icon with tooltip ([8e3f667](https://github.com/Reaparr/Reaparr/commit/8e3f6674e86f12a10efee505175fdb6b01d54076))
* **WebAPI:** Use the seeded database in memory fixture factories ([f3097e7](https://github.com/Reaparr/Reaparr/commit/f3097e7d769519b4b5af4efd7e2dbd361c82a3c8))
* **Web-UI:** Use unquoted numeric keys in activity test fixtures ([cf0e67f](https://github.com/Reaparr/Reaparr/commit/cf0e67fefd683c45230ed5c553d4f0547da90146))
* **WebAPI:** Verify Unraid rollout image and readiness ([1714d66](https://github.com/Reaparr/Reaparr/commit/1714d6602852fcab85560e8b3b893571b815cc1d))
* **WebAPI:** Wait for hosted shutdown before deleting test fixtures ([efc3199](https://github.com/Reaparr/Reaparr/commit/efc3199d0149739e4f53cae9084aede1b721a024))
* **WebAPI:** Wait for the download queue during host shutdown ([d825a45](https://github.com/Reaparr/Reaparr/commit/d825a45b4c1edf193306381205e52627ecd9e8b1))


### Performance Improvements

* **WebAPI:** Allocate HTTP handler mocks on demand ([e73263e](https://github.com/Reaparr/Reaparr/commit/e73263ec8a2791cdec911e2bc207aaafa6d90157))
* **WebAPI:** Evaluate test seed configuration once ([5cfd495](https://github.com/Reaparr/Reaparr/commit/5cfd495a770b368fc45da62a7702810a53bc8bb6))
* **WebAPI:** Limit download queue reads to eligible branches ([0988786](https://github.com/Reaparr/Reaparr/commit/0988786134522c72bda661f61d5cda3c56e93363))
* **WebAPI:** Reduce download progress publication latency ([166703b](https://github.com/Reaparr/Reaparr/commit/166703be0bb38945da0005ca69f63591d9e8e93d))
* **WebAPI:** Reduce test fixture startup and logging overhead ([98e9b4e](https://github.com/Reaparr/Reaparr/commit/98e9b4e8ef45bf50174e0f17c44bd394b999f088))
* **WebAPI:** Run InspectCode with four workers ([5aec0aa](https://github.com/Reaparr/Reaparr/commit/5aec0aa04057117e61ec284548dd6ef8075a17c2))


### Reverts

* Revert "build(WebAPI): Upgrade Quartz schema with new execution history and job status tables" ([79663db](https://github.com/Reaparr/Reaparr/commit/79663db0e9b2f15ee236252698cc05f5ef8a4e98))

# [0.41.0-dev.6](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.5...v0.41.0-dev.6) (2026-11-22)


### Bug Fixes

* **WebAPI:** Allow draft release verification ([baa1eff](https://github.com/Reaparr/Reaparr/commit/baa1efff96ccf26731d6c7b0991c8130c91b3a40))
* **Web-UI:** Authenticate deferred PostHog source-map injection ([5c247c1](https://github.com/Reaparr/Reaparr/commit/5c247c189b776c38faf60edf05919a237f501f76))
* **WebAPI:** Bound live log history retention ([135011a](https://github.com/Reaparr/Reaparr/commit/135011a5cb12f3190f53fe4e5e0ee8205a92c860))
* **WebAPI:** Build release artifacts before publishing ([e7b7ba8](https://github.com/Reaparr/Reaparr/commit/e7b7ba8746067d3b1d6acb45279927cd0f9279c7))
* **WebAPI:** Build release artifacts before publishing ([e48e6a1](https://github.com/Reaparr/Reaparr/commit/e48e6a13fed839ea04b5a1ac84ac3a6173a9cce3))
* **WebAPI:** Expire historical download retry cooldowns ([530a02d](https://github.com/Reaparr/Reaparr/commit/530a02dd0776a64ad6821240ef920d1f202bacc0))
* **WebAPI:** Fix background command and download memory retention ([#721](https://github.com/Reaparr/Reaparr/issues/721)) ([184b076](https://github.com/Reaparr/Reaparr/commit/184b07619ff660f672219abc2c8b41465113c483))
* **WebAPI:** Preserve buffered progress during flush failures ([90efec3](https://github.com/Reaparr/Reaparr/commit/90efec30c6d06990acd6af855f7e4d9d02b93de9))
* **WebAPI:** Preserve caller permissions in desktop workflow ([c82746e](https://github.com/Reaparr/Reaparr/commit/c82746e78b1a14691de5274f9a0400bc32a6e611))
* **WebAPI:** Preserve deletion notifications and pause progress ordering ([80d0a2b](https://github.com/Reaparr/Reaparr/commit/80d0a2bd7275342fdfe00873754f1afff58b2844))
* **Web-UI:** Preserve Vue setup initialization order ([b4d6435](https://github.com/Reaparr/Reaparr/commit/b4d643578ecdd6c4d132cd5b78f60aa4d78331c4))
* **WebAPI:** Release deleted download progress tracking ([0193976](https://github.com/Reaparr/Reaparr/commit/0193976da3ebd563484d40ab184cc32e8fbc6e59))
* **WebAPI:** Repair desktop release workflow shell syntax ([db08b95](https://github.com/Reaparr/Reaparr/commit/db08b953f2234ff138467de07cd2d85879c46f21))
* **WebAPI:** Resolve InspectCode warnings ([c1510b5](https://github.com/Reaparr/Reaparr/commit/c1510b55194e655608302713e9d1325c04afb6ad))
* **Web-UI:** Restore dialog and tree table type contracts ([e92032a](https://github.com/Reaparr/Reaparr/commit/e92032a62ed1ab05290a33a582a498e8acdda075))
* **Web-UI:** Restore the English photo viewer counter ([e6d87e9](https://github.com/Reaparr/Reaparr/commit/e6d87e9cd040fd5a09edf995ca7d13f481364ef0))
* **Web-UI:** Restore writable video file selection ([041210e](https://github.com/Reaparr/Reaparr/commit/041210e87b3293ba09b6f3e49298c5a62825f45a))
* **WebAPI:** Scope background command dependency lifetimes ([f74eab3](https://github.com/Reaparr/Reaparr/commit/f74eab32ac5eebb20443dbf2770db1b58f0ce581))
* **WebAPI:** Separate PR build checks from release publishing ([6f74d7b](https://github.com/Reaparr/Reaparr/commit/6f74d7bcd8cc7a21703ead726f80d11a467ee1fc))

# [0.41.0-dev.5](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.4...v0.41.0-dev.5) (2026-11-18)


### Bug Fixes

* **WebAPI:** Allow draft release verification ([9c82446](https://github.com/Reaparr/Reaparr/commit/9c824461bd26164e5fc192151df6c3c2211ccc9d))

# [0.41.0-dev.4](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.3...v0.41.0-dev.4) (2026-11-18)


### Bug Fixes

* **Web-UI:** Accept only current directory lookup results ([4dd78af](https://github.com/Reaparr/Reaparr/commit/4dd78affcad5561f16aad53c4ac4e60bf50b788b))
* **WebAPI:** Accept string photo selections in download previews ([bf47833](https://github.com/Reaparr/Reaparr/commit/bf478334b80d03bb3cb0e0f26743b43fa2c451aa))
* **WebAPI:** Address downloader review findings and regression coverage ([f33e1f4](https://github.com/Reaparr/Reaparr/commit/f33e1f49d6a49a09d62fa80b6659808af087f3ca))
* **WebAPI:** Aggregate parallel library refresh results safely ([cde3c4d](https://github.com/Reaparr/Reaparr/commit/cde3c4d54fe81a84315d26e65ce1953c43975a70))
* **Web-UI:** Align download requests with current API contracts ([75c825c](https://github.com/Reaparr/Reaparr/commit/75c825c33a5e4d1e23c053fbb17ab9f4e63958d7))
* **Web-UI:** Align media quality contracts and browser workflows ([818f9f9](https://github.com/Reaparr/Reaparr/commit/818f9f9aa0b426a44aa2a567a0c18af66920c783))
* **Web-UI:** Align overview metadata with library visibility ([136bc3e](https://github.com/Reaparr/Reaparr/commit/136bc3ecaa9dabdee131313722f052d381adfbef))
* **WebAPI:** Allow comparison invalidation after jobs disappear ([badf44c](https://github.com/Reaparr/Reaparr/commit/badf44c1d58a41db6763bc65696542eb94649e8f))
* **Web-UI:** Apply the first server connection check status ([0f79b15](https://github.com/Reaparr/Reaparr/commit/0f79b15509b6a0718d4ae3d1e602ce61c4d33b01))
* **Web-UI:** Apply updates only after successful downloads ([d9e38dc](https://github.com/Reaparr/Reaparr/commit/d9e38dc4384b5d7446a5d3068ce0d690f87234fc))
* **WebAPI:** Authenticate trusted headers on the current request ([c115c22](https://github.com/Reaparr/Reaparr/commit/c115c22bc50b07ab1ac29fbd655f4423f873fb85))
* **WebAPI:** Await complete Seq export in SignalR regression ([1216d30](https://github.com/Reaparr/Reaparr/commit/1216d30d82144deb0e42ac55928df6b93458e91c))
* **WebAPI:** Await DASH terminal persistence and process shutdown ([50bacde](https://github.com/Reaparr/Reaparr/commit/50bacde402d8f05a1ac617387c2e99c891711c18))
* **WebAPI:** Await persisted library refresh convergence ([b1d3c9f](https://github.com/Reaparr/Reaparr/commit/b1d3c9fb7e730e731a8ab3a1f8ef5e1185107ee4))
* **WebAPI:** Block active content in proxied Plex image responses ([2269299](https://github.com/Reaparr/Reaparr/commit/226929998ec51d67ab19f3dde0a3966cd62125a6))
* **WebAPI:** Bound test pipeline and shard Cypress locally ([0c97d3c](https://github.com/Reaparr/Reaparr/commit/0c97d3cd57dae98cda7f030626a9b78dc9f77645))
* **Web-UI:** Cancel pending photo selection when clearing ([59a94dc](https://github.com/Reaparr/Reaparr/commit/59a94dc1068d519c3028fdad6609081099cf2d47))
* **Web-UI:** Cancel stale session layout callbacks ([21472ce](https://github.com/Reaparr/Reaparr/commit/21472ce5836c1e4181a22185346300309623aafc))
* **WebAPI:** Change permissions from write to read for contents ([35d8f17](https://github.com/Reaparr/Reaparr/commit/35d8f1795d8125c1db239a2a2c7b59b2997b0f44))
* **WebAPI:** Check remaining disk space for resumed downloads ([320844c](https://github.com/Reaparr/Reaparr/commit/320844ce694dbedc9202f36432e06adf6a96163d))
* **WebAPI:** Classify custom LAN connections from their full URL ([bd0441f](https://github.com/Reaparr/Reaparr/commit/bd0441fdf8187198653a75d106625596225d4fcf))
* **WebAPI:** Clean default desktop artifacts while preserving publish output ([079e531](https://github.com/Reaparr/Reaparr/commit/079e53170f1d18d900f359c15cd09ad5cb443d36))
* **Web-UI:** Clear expired sessions and cancel stale requests ([6cd67e6](https://github.com/Reaparr/Reaparr/commit/6cd67e6e8e7f2cbe185cbb56bb0e38ad52744186))
* **WebAPI:** Clear previous token on failed request ([47d7c46](https://github.com/Reaparr/Reaparr/commit/47d7c46a08c7e00bf70a70586111374fa394a037))
* **Web-UI:** Clear route search when resetting media filters ([b1e2b36](https://github.com/Reaparr/Reaparr/commit/b1e2b36ec1c154146c0e6c3027bfe7acbb3b71bf))
* **Web-UI:** Close live connections before resetting a session ([cc37f5d](https://github.com/Reaparr/Reaparr/commit/cc37f5d22a39c13b872a5c2f59764ef2e0e2eba5))
* **Web-UI:** Complete logout after connection teardown fails ([9f84e96](https://github.com/Reaparr/Reaparr/commit/9f84e9685c15206fd56a18dc7d51791f9d15e37d)), closes [#2](https://github.com/Reaparr/Reaparr/issues/2)
* **WebAPI:** Configure logging sinks independently of telemetry ([9bdb2e9](https://github.com/Reaparr/Reaparr/commit/9bdb2e9127b4fa0b563570ae5db6d56aeeb254e9))
* **WebAPI:** Continue waiting file moves after cancelled work ([97fe3b4](https://github.com/Reaparr/Reaparr/commit/97fe3b426ca21a3bceaf6bd9ffee16bd0bd346d9))
* **WebAPI:** Convert photo previews without native dimensions ([9664ec3](https://github.com/Reaparr/Reaparr/commit/9664ec322cdfbc1b3b7da158a6fe723486be6f90))
* **Web-UI:** Correct component and Cypress type contracts ([dc53639](https://github.com/Reaparr/Reaparr/commit/dc5363985d5cd4d859b5ca2b792e56fb46bc6e6e))
* **Web-UI:** Correct directory browser lint indentation ([9497035](https://github.com/Reaparr/Reaparr/commit/949703562d3fc05813a262bc8e60082689a340a3))
* **Web-UI:** Correct photo library navigation and refresh presentation ([8a2f663](https://github.com/Reaparr/Reaparr/commit/8a2f663a05ebc46e611843b976231391d99e14b4))
* **WebAPI:** Disable forwarded headers when the proxy allowlist has no valid entries ([1eefa70](https://github.com/Reaparr/Reaparr/commit/1eefa70eff6ffad96abb5fc69238632157b7d0f8))
* **Web-UI:** Display the authoritative update target version ([8122469](https://github.com/Reaparr/Reaparr/commit/812246904f1e5884fada69b2ca07c4cfa61eda4f))
* **WebAPI:** Distinguish HTTP interruptions from storage failures ([c4a94a0](https://github.com/Reaparr/Reaparr/commit/c4a94a003eecc4f586851a73896043e77b425467))
* **WebAPI:** Emit numeric IMDb identifiers in Torznab responses ([ee0ed94](https://github.com/Reaparr/Reaparr/commit/ee0ed94b87c02939be02830319b95f3031b6efc9))
* **Web-UI:** Enable keyboard directory navigation ([8c7e033](https://github.com/Reaparr/Reaparr/commit/8c7e033299c167307cb1eb39373818f9926ee558))
* ensure verify-release job runs before parallel uploads ([dc8233f](https://github.com/Reaparr/Reaparr/commit/dc8233fd0edbaf23cbc9b5b203bd1b45ffd99c90))
* **WebAPI:** Exclude disabled accounts from automatic token selection ([88a55f2](https://github.com/Reaparr/Reaparr/commit/88a55f24b724049edeb30b62b5763da78e451bc9))
* **WebAPI:** Exclude disabled libraries from sync recovery ([9920ef5](https://github.com/Reaparr/Reaparr/commit/9920ef5d98b454bf47dda9f4277afe00c28f4275))
* **WebAPI:** Finish DASH stop after expected cancellation ([b8da336](https://github.com/Reaparr/Reaparr/commit/b8da3363a27b13231503272f526ccefbc36158b6)), closes [#18](https://github.com/Reaparr/Reaparr/issues/18)
* **WebAPI:** Gate desktop initialization on instance ownership ([aab653a](https://github.com/Reaparr/Reaparr/commit/aab653a1c88baa27abd49d1b3154a895db50430d))
* **WebAPI:** Generate lyrics streams in shared media fixtures ([6513b21](https://github.com/Reaparr/Reaparr/commit/6513b210f3f1943fa8a055cbf2460cd439472755))
* **Web-UI:** Handle confirm button keyboard activation ([4701417](https://github.com/Reaparr/Reaparr/commit/470141722cd33bd19b1af412601994e66164bf81))
* **Web-UI:** Handle directory navigation keyboard events ([8524cda](https://github.com/Reaparr/Reaparr/commit/8524cda57f98f7ffaa9e7ffb15279cdf3b5e70d1))
* **WebAPI:** Handle Plex thumbnail not found response ([6e9e447](https://github.com/Reaparr/Reaparr/commit/6e9e447eba076f78c81dc60368a0924490df5027))
* **WebAPI:** Handle relaunch signals in browser-only desktop mode ([70a7b7d](https://github.com/Reaparr/Reaparr/commit/70a7b7dab20587a03ed6e70d08133d79834ef7ff))
* **WebAPI:** Harden authentication, image responses and release credentials ([#719](https://github.com/Reaparr/Reaparr/issues/719)) ([9429846](https://github.com/Reaparr/Reaparr/commit/942984600ea2b99023819a57275d3adee7123eef))
* **WebAPI:** Hide explicit media from disabled servers ([ef1be32](https://github.com/Reaparr/Reaparr/commit/ef1be32d66bddb2f9e2c056882d794244c3c41e5))
* **Web-UI:** Hide the loading bar during photo folder navigation ([758e275](https://github.com/Reaparr/Reaparr/commit/758e27505a9ba96fb0123554251c8467f386d008))
* **Web-UI:** Ignore malformed comparison completion updates ([9a627ba](https://github.com/Reaparr/Reaparr/commit/9a627ba8055d386ffd4454d954313664e25e8a8e)), closes [#1](https://github.com/Reaparr/Reaparr/issues/1)
* **Web-UI:** Ignore obsolete media overview requests ([6d539f9](https://github.com/Reaparr/Reaparr/commit/6d539f9d8730096c4782106e345daacd9cdaf4ce))
* **Web-UI:** Ignore superseded initialization status emissions ([558ce1c](https://github.com/Reaparr/Reaparr/commit/558ce1c65b2f34d6561627e7601093272937e9f8))
* **WebAPI:** Improve reliability, update handling and UI workflows ([#713](https://github.com/Reaparr/Reaparr/issues/713)) ([8659b1d](https://github.com/Reaparr/Reaparr/commit/8659b1deaaf9a1dac2526729a053ba3304136e2b))
* **WebAPI:** Include stale libraries in active comparison checks ([fd4fe57](https://github.com/Reaparr/Reaparr/commit/fd4fe570b4f6ccc9535f018c38026efbbf159128))
* **WebAPI:** Inherit caller workflow permissions ([53c6f4c](https://github.com/Reaparr/Reaparr/commit/53c6f4c5fdde3cc2cc56b7c25e0208195c4b5e4b))
* **WebAPI:** Initialize integration test culture invariantly ([fe729c8](https://github.com/Reaparr/Reaparr/commit/fe729c871c35b1d42a1f395ae89956e26d1bcfa5))
* **WebAPI:** Invalidate comparison scopes for forced library syncs ([8cb8466](https://github.com/Reaparr/Reaparr/commit/8cb84662c7e56f8981dbc33e1eaf49ae17e6e015))
* **WebAPI:** Invalidate connection checks without blocking configuration saves ([d04a839](https://github.com/Reaparr/Reaparr/commit/d04a839d013023caea0cee35475f1f1a26502d02))
* **WebAPI:** Invalidate connection health when its URL changes ([e12ca51](https://github.com/Reaparr/Reaparr/commit/e12ca517bb44720dfa9d898d87acfc0c2279a6ec))
* **WebAPI:** Isolate mixed-media progress log tracking ([e625ddb](https://github.com/Reaparr/Reaparr/commit/e625ddbd66e9898f3b50419bebb8379597cdf351))
* **Web-UI:** Keep account access histories separate ([8a03b30](https://github.com/Reaparr/Reaparr/commit/8a03b3008aafa012715142ab91afa3807a426c54))
* **Web-UI:** Keep aggregate artist quality labels informational ([c5501d9](https://github.com/Reaparr/Reaparr/commit/c5501d9b7ddf44c26640dcc5fdea4cddd6d16c44))
* **WebAPI:** Keep authenticated thumbnails out of shared caches ([d401fb2](https://github.com/Reaparr/Reaparr/commit/d401fb2373490bfd824731907b8c67de7412a7be))
* **Web-UI:** Keep destination selection available after preview failure ([b50e132](https://github.com/Reaparr/Reaparr/commit/b50e132e4e7e9630f0a3acd1823968ee24b920b6))
* **Web-UI:** Keep download details scoped to each dialog opening ([6f2b238](https://github.com/Reaparr/Reaparr/commit/6f2b238544a76931d991e13de2b285261f82acdb))
* **WebAPI:** Keep download queue alive after individual check failures ([e9695fa](https://github.com/Reaparr/Reaparr/commit/e9695faf03e8a82fb965b6364707299aa776e50e))
* **Web-UI:** Keep failed notification actions retryable ([ab51c87](https://github.com/Reaparr/Reaparr/commit/ab51c87d9974c1144aa3c357e505879eeec2f2fb))
* **Web-UI:** Keep mobile poster menus measurable in Firefox ([6ce4118](https://github.com/Reaparr/Reaparr/commit/6ce4118c42aa3551a40bfe23c94c8339478726d0))
* **WebAPI:** Keep ownership updates valid for non-comparable libraries ([4233a8c](https://github.com/Reaparr/Reaparr/commit/4233a8ce8ee419b2c2b5c7d1942f91a952dd2314))
* **Web-UI:** Keep server dialogs open when disabling fails ([c47044c](https://github.com/Reaparr/Reaparr/commit/c47044cb5b6f44a9ceae3708d5afabb655c9650c))
* **Web-UI:** Keep viewport test resize handlers synchronous ([da6653d](https://github.com/Reaparr/Reaparr/commit/da6653d92b959a952b3f2367433f9b23d413a5c1))
* **WebAPI:** Launch the packaged Linux AppImage when requested ([ea05f64](https://github.com/Reaparr/Reaparr/commit/ea05f64dbbdac072efa6abe7f09cd108ddb10843))
* **WebAPI:** Limit move retries and require manual restart ([8ebf23b](https://github.com/Reaparr/Reaparr/commit/8ebf23b5e3d6276196067f58774f6a7c7b1ccb61)), closes [#8](https://github.com/Reaparr/Reaparr/issues/8)
* **WebAPI:** Limit pipeline deadline to test jobs ([272d8dc](https://github.com/Reaparr/Reaparr/commit/272d8dccf0e2feaf2175e2048c74d79ce57aa5ef))
* **WebAPI:** Limit publishing credentials to semantic release steps ([bed0c75](https://github.com/Reaparr/Reaparr/commit/bed0c754d3005ffad977e5cdcba41545fdd65f6e))
* **Web-UI:** Localize the comparison-state sort option ([fe02ec6](https://github.com/Reaparr/Reaparr/commit/fe02ec698a33a2d4c005f59bba9a0f8765ff31a6))
* **Web-UI:** Lock credential fields during load and save ([4566b5d](https://github.com/Reaparr/Reaparr/commit/4566b5d224a8fc2e517913fcb24853dd26d3c3ab))
* **WebAPI:** Log truthful desktop dry-run plans ([e0910a4](https://github.com/Reaparr/Reaparr/commit/e0910a4469d71d6e153b79fcc455b3f561a27f31))
* **WebAPI:** Log truthful desktop dry-run plans ([9001165](https://github.com/Reaparr/Reaparr/commit/900116519a1d2f78305e3d0df1582f1bb0030110))
* **WebAPI:** Make download previews independent of existing tasks ([1ca655a](https://github.com/Reaparr/Reaparr/commit/1ca655a6983b98c7504a0a6328ecdd220ec005ef))
* **WebAPI:** Mark unmatched empty remote shows as missing ([2f7df6f](https://github.com/Reaparr/Reaparr/commit/2f7df6f646ac05448991588c2527fd1dbcd3b5c9)), closes [#12](https://github.com/Reaparr/Reaparr/issues/12)
* **WebAPI:** Mask Plex authentication token request fields ([772e79c](https://github.com/Reaparr/Reaparr/commit/772e79c093d6b6cafe067e871d23a3e9e20a2800))
* **WebAPI:** Match daily episode searches by air date ([7eb19b2](https://github.com/Reaparr/Reaparr/commit/7eb19b22d22d79ba57b6a422be0a9064ede1e820))
* **WebAPI:** Match daily episode searches by air date ([011ce32](https://github.com/Reaparr/Reaparr/commit/011ce32b9be9eee01f89d5c1fa4c65b5f3928c25))
* **WebAPI:** Match daily episode searches by air date ([2fb1ad6](https://github.com/Reaparr/Reaparr/commit/2fb1ad648d805cfe281040a18e7bfdd68651e810))
* **WebAPI:** Match TV children by Plex parent rating keys ([aeccd51](https://github.com/Reaparr/Reaparr/commit/aeccd51a92fb258adef5dfec421918386cd82702))
* **Web-UI:** Name the download log toolbar controls ([8ee8afd](https://github.com/Reaparr/Reaparr/commit/8ee8afd3d7dc8f83906e71f26ab7cd8836273067))
* **WebAPI:** Normalize media search queries consistently ([47736bb](https://github.com/Reaparr/Reaparr/commit/47736bb891c33b022aaa03fd98e16fb133400fed))
* **WebAPI:** Omit absent SDK union fields from mock Plex responses ([4c8f667](https://github.com/Reaparr/Reaparr/commit/4c8f66752e5befe48b3d10a55b4a99ec4903f81c))
* **WebAPI:** Open the development UI in browser-only desktop mode ([423b482](https://github.com/Reaparr/Reaparr/commit/423b482109f4ab3f080402202e43e791d0d7a27d))
* **WebAPI:** Order download snapshots with patch publication ([67934d2](https://github.com/Reaparr/Reaparr/commit/67934d26d80d120d8a45533793527b5af1a80981))
* **WebAPI:** Persist exact DASH output size before completion ([49b0af6](https://github.com/Reaparr/Reaparr/commit/49b0af6284d76b8a37c5e26d957ee2a21916e12c)), closes [#7](https://github.com/Reaparr/Reaparr/issues/7)
* **WebAPI:** Persist the submitted disclaimer choice ([046b329](https://github.com/Reaparr/Reaparr/commit/046b329453e35719175e091193700c07bfa17943))
* **WebAPI:** Pin Chrome across parallel Cypress workers ([735f671](https://github.com/Reaparr/Reaparr/commit/735f671751955ad24698bc29a9558d30e7d4fc75))
* **Web-UI:** Preserve account dialog ownership during saves ([3b7502e](https://github.com/Reaparr/Reaparr/commit/3b7502eb74abc3bb26aa973893a727a7f3c452c0))
* **Web-UI:** Preserve account drafts when saving fails ([7f0c362](https://github.com/Reaparr/Reaparr/commit/7f0c362a442d7cbb8a96d45d0e9a4b9aeeeabef5))
* **WebAPI:** Preserve account refresh failures in results ([f561bf8](https://github.com/Reaparr/Reaparr/commit/f561bf8b95f90cb68c6ed16add97a4c7e502eb19))
* **WebAPI:** Preserve assigned and default folder roles ([9c133e7](https://github.com/Reaparr/Reaparr/commit/9c133e7477e2858798a016ab7fdda6df348bc57d))
* **WebAPI:** Preserve authoritative update check failures ([6ae2890](https://github.com/Reaparr/Reaparr/commit/6ae289040bca3370728b6fb007c62faa1ae106b0))
* **WebAPI:** Preserve comparison records when scheduler deletion fails ([e03edb1](https://github.com/Reaparr/Reaparr/commit/e03edb1b430a74ef186f609676cb89b959de42df))
* **WebAPI:** Preserve comparisons when job cancellation fails ([f53f4b6](https://github.com/Reaparr/Reaparr/commit/f53f4b672c0cd530207861011ac723d68274f69f))
* **WebAPI:** Preserve current comparison state in media details ([fd30330](https://github.com/Reaparr/Reaparr/commit/fd303307ce70594190d1a35c465f0d01a30d6051))
* **WebAPI:** Preserve custom connection ownership during refresh ([9b06517](https://github.com/Reaparr/Reaparr/commit/9b06517eddd0986f29cdd44a2139e74436f8392b))
* **WebAPI:** Preserve DASH cancellation result ([4fff125](https://github.com/Reaparr/Reaparr/commit/4fff1257060e037c1a5d511bfb7ce6edf4a1cc3c))
* **WebAPI:** Preserve desktop restore control during publish ([6703e6f](https://github.com/Reaparr/Reaparr/commit/6703e6fc959e281df9e4b8c0fa5f7714f8cd52bd))
* **WebAPI:** Preserve durable progress when resuming paused moves ([1fa84a6](https://github.com/Reaparr/Reaparr/commit/1fa84a69a0b6f828713f85abffc3d0fd3cfb16a7))
* **WebAPI:** Preserve explicit season zero in Torznab searches ([6dd43e7](https://github.com/Reaparr/Reaparr/commit/6dd43e75503b0c26474622f2cdc4ed7a952a3a9b))
* **Web-UI:** Preserve failed credential saves and editable drafts ([3c8c2ab](https://github.com/Reaparr/Reaparr/commit/3c8c2ab0ebd88f8ab4b9bbfcc31b75472e3fddf5))
* **Web-UI:** Preserve failed download action results ([867fe25](https://github.com/Reaparr/Reaparr/commit/867fe25d4305b27e7cd16bbd5384ef96e2b82a8f))
* **Web-UI:** Preserve failed folder writes and dialog recovery ([ba02bbf](https://github.com/Reaparr/Reaparr/commit/ba02bbfcc713d0c39541b3aa03dbb6e473b35a3a))
* **WebAPI:** Preserve identity and persistence in login cookies ([2402445](https://github.com/Reaparr/Reaparr/commit/2402445c2d12a4a61460ad475663701b716c7a58))
* **Web-UI:** Preserve legacy descending title routes ([313026d](https://github.com/Reaparr/Reaparr/commit/313026de04ba44aa94d62e78c1a5c9767876e4a7))
* **WebAPI:** Preserve logger lifecycle and existing sinks ([6906137](https://github.com/Reaparr/Reaparr/commit/690613751a644e0d30125cc9be3e78ead50006b4))
* **WebAPI:** Preserve music refresh cancellation without false errors ([9dd9b35](https://github.com/Reaparr/Reaparr/commit/9dd9b35990cebd71b8f10f9cd64497868220364a))
* **Web-UI:** Preserve notification recovery and directory focus ([6304543](https://github.com/Reaparr/Reaparr/commit/630454309dea39c700aea816bf758061c41b23c5))
* **Web-UI:** Preserve overview metadata when searches replace initialization ([e63d088](https://github.com/Reaparr/Reaparr/commit/e63d088aec242474879ac953a5c0baf46ee1490e))
* **Web-UI:** Preserve pending photo navigation during resize ([b10d0f2](https://github.com/Reaparr/Reaparr/commit/b10d0f2b54fd7554ff1016c2d49a632b5aa24b74))
* **WebAPI:** Preserve per-track music download placement ([df93325](https://github.com/Reaparr/Reaparr/commit/df933257a62b7a4c569560c987928f5e0cbba437))
* **Web-UI:** Preserve photo inspector membership pages ([c509a0b](https://github.com/Reaparr/Reaparr/commit/c509a0bd28ee2b8138842d214836ccb5f50b3be0))
* **WebAPI:** Preserve quality sorting after video quality rename ([d9bbd5e](https://github.com/Reaparr/Reaparr/commit/d9bbd5e05a47000885d46f35735dd41c755ad9b2))
* **WebAPI:** Preserve queue admission ownership ([03f929f](https://github.com/Reaparr/Reaparr/commit/03f929f2756b76ddc9f4d6026e5aa2aacb29b8e0))
* **WebAPI:** Preserve resolution labels in comparison navigation ([19bb118](https://github.com/Reaparr/Reaparr/commit/19bb118155a310e71f7bbab13eb35d38870a55f6))
* **Web-UI:** Preserve server access before library discovery ([0cfae85](https://github.com/Reaparr/Reaparr/commit/0cfae85fbc23c4c24fc9ea8be8887c686baf9c52))
* **WebAPI:** Preserve settings module subscriptions after reset ([1f18da8](https://github.com/Reaparr/Reaparr/commit/1f18da8629259e90ef8e392e7477d5ad856b854f))
* **Web-UI:** Preserve successful account deletion across refresh failures ([d65562f](https://github.com/Reaparr/Reaparr/commit/d65562fc47c72a6d98c10586477f83a910752ee8))
* **Web-UI:** Preserve the session when logout fails ([8f9228b](https://github.com/Reaparr/Reaparr/commit/8f9228b4ec35a2952203899f14e1e29df35e4e81))
* **Web-UI:** Preserve token generation failures and recovery ([b9c08a9](https://github.com/Reaparr/Reaparr/commit/b9c08a985ae06b05b1d69ed1d54a91fb856baa04))
* **data:** prevent music comparison inspection stalls ([7374c38](https://github.com/Reaparr/Reaparr/commit/7374c3817c38e62b20a83efa800d96452b09dc68))
* **Web-UI:** Prevent overlapping login attempts ([879eff2](https://github.com/Reaparr/Reaparr/commit/879eff2e636cd87bde17c14a6571bac6cbddce0d))
* **WebAPI:** Prevent Qodana from analyzing generated files ([c5d0b7d](https://github.com/Reaparr/Reaparr/commit/c5d0b7d3dc7cce4a20c0869ed4f986001db7a3f8))
* **WebAPI:** Prevent sync execution for disabled servers ([f1228e9](https://github.com/Reaparr/Reaparr/commit/f1228e983da30eb114c277e5bf72e380e61f2993))
* **WebAPI:** Prevent waiting rebuilds from blocking library syncs ([a601406](https://github.com/Reaparr/Reaparr/commit/a601406cf06d4bc31f846ad279b56182f784d987))
* **WebAPI:** Propagate download scheduling failures before cooldown ([2e0e37e](https://github.com/Reaparr/Reaparr/commit/2e0e37e4f90405d3d7378cf4b1fc85634152d8ea))
* **WebAPI:** Propagate settings recovery failures without silent parse defaults ([d1f92de](https://github.com/Reaparr/Reaparr/commit/d1f92de4cdd5171d02c2165eccfd680e7a2a5831))
* **WebAPI:** Protect managed connection ownership and deletion ([a6c1534](https://github.com/Reaparr/Reaparr/commit/a6c1534d447da273635ce3a463d329a307a8143a))
* **WebAPI:** Queue every part of multipart TV episodes ([69c1d6e](https://github.com/Reaparr/Reaparr/commit/69c1d6e895b600b5d2e091aad37d09094879c8de))
* **WebAPI:** Read all GitHub release pages ([e417a53](https://github.com/Reaparr/Reaparr/commit/e417a53c21f0668efdbac206c555c487dcc1c734))
* **WebAPI:** Read complete desktop relaunch signals ([c513674](https://github.com/Reaparr/Reaparr/commit/c5136745924a160d4731f815f63f5e479fc5116f))
* **WebAPI:** Recalculate scheduled shares after cap changes ([ae2d9c2](https://github.com/Reaparr/Reaparr/commit/ae2d9c29aadf5b8ae32a418712b004ffc366fc03))
* **WebAPI:** Recheck connections within status persistence transaction ([20fbd75](https://github.com/Reaparr/Reaparr/commit/20fbd75c47f15856978e5db40384758cb1531861))
* **WebAPI:** Reconcile confirmed empty television libraries ([3748c5d](https://github.com/Reaparr/Reaparr/commit/3748c5d151df39b8c03ea1ff6881392e51990560))
* **Web-UI:** Reconcile downloads after reconnecting ([a1fd301](https://github.com/Reaparr/Reaparr/commit/a1fd3010e0b593811c9cbaffc80cc514a4f50df3))
* **WebAPI:** Reconcile ready-to-move downloads during startup ([da26a18](https://github.com/Reaparr/Reaparr/commit/da26a1871635c1be1646507511cf67950307cc16))
* **WebAPI:** Reconcile removed connections during server health checks ([617d4d0](https://github.com/Reaparr/Reaparr/commit/617d4d07b957990c1bd3cbd88eb2dedb0beb3d16))
* **WebAPI:** Recover interrupted download restarts safely ([3c1b8e3](https://github.com/Reaparr/Reaparr/commit/3c1b8e30a2d068c7a4bcec02e747a83274f3319f))
* **WebAPI:** Recover interrupted library syncs and persist cancellation ([e41f52e](https://github.com/Reaparr/Reaparr/commit/e41f52e8a630e2b3e9bc1abe9d5e8d3e51904fe9))
* **Web-UI:** Recover music Back navigation from invalid library IDs ([fe362d7](https://github.com/Reaparr/Reaparr/commit/fe362d70eec6bf56f6d0f506e2febe9336b68dbf))
* **WebAPI:** Recover music comparisons after interrupted invalidation ([e50ae6c](https://github.com/Reaparr/Reaparr/commit/e50ae6c67220c2badf90e7af60c7b4c3e263e5ad))
* **WebAPI:** Refresh download clients after bulk clearing ([b4f184b](https://github.com/Reaparr/Reaparr/commit/b4f184b22a2d622b83200a0be64f50c6ebdfb7ca))
* **Web-UI:** Refresh downloads once per notification ([34260ea](https://github.com/Reaparr/Reaparr/commit/34260eaf3f9138a8d40d0f8f96c67397883e5f3e))
* **WebAPI:** Refresh library totals for unchanged snapshots ([d872196](https://github.com/Reaparr/Reaparr/commit/d872196608e006903b3f4223493733b84a6197a5))
* **Web-UI:** Refresh media from successful comparison completion events ([3f7ba26](https://github.com/Reaparr/Reaparr/commit/3f7ba26f94dbc8959392e6cc8d3f71e5f8fdb1aa))
* **Web-UI:** Refresh sync queue state from authoritative snapshots ([13171e2](https://github.com/Reaparr/Reaparr/commit/13171e24198069fc00ea9526d9cc46f404eee807))
* **WebAPI:** Reject ambiguous packaged AppImage launches ([228c1fd](https://github.com/Reaparr/Reaparr/commit/228c1fdf6f081b3b262d5cd80bf0c46851cef4d7))
* **WebAPI:** Reject incompatible default library destinations ([c8974d7](https://github.com/Reaparr/Reaparr/commit/c8974d7fa6bb3d91bc08c86f8e13db444b744adc))
* **WebAPI:** Reject invalid saved integration and connection URLs ([cc24cdb](https://github.com/Reaparr/Reaparr/commit/cc24cdbb36b6c9f62d146bd1866dc09f6f261bce))
* **Web-UI:** Remove duplicate library sync fixture import ([ed78a3e](https://github.com/Reaparr/Reaparr/commit/ed78a3e99dca6d3036264ea2cd9dc131323b6808))
* **WebAPI:** Remove unsupported Community Qodana PR scan ([14e8d10](https://github.com/Reaparr/Reaparr/commit/14e8d101bff456ac19d4bfc7ac40d5ed441d7646))
* **Web-UI:** Render membership-scoped photo album assets ([34ee43e](https://github.com/Reaparr/Reaparr/commit/34ee43e72a751ac1c648576f46a914d7b2a825c5))
* **Web-UI:** Repair CI lint and component test contracts ([841d854](https://github.com/Reaparr/Reaparr/commit/841d854adb64eb3224fe40c93cc74bcd73b50d37))
* **WebAPI:** Repair desktop release workflow shell syntax ([07bc9e3](https://github.com/Reaparr/Reaparr/commit/07bc9e351caab86ba28b79c23274036da2e489fb))
* **WebAPI:** Report known download failures as torrent errors ([d0add8a](https://github.com/Reaparr/Reaparr/commit/d0add8a1b83ff988c3865bd7feb2db19285bb22f))
* **Web-UI:** Report photo select-all metadata failures ([a44f148](https://github.com/Reaparr/Reaparr/commit/a44f148ae0b2f3a47da7246acbbfcfcef52d3ab1))
* **WebAPI:** Require Sonarr setup after connection settings change ([40a9159](https://github.com/Reaparr/Reaparr/commit/40a9159a61febf2d5e35f31292c3a9a5707cb1dd))
* **Web-UI:** Require validation for current Plex credentials ([7129415](https://github.com/Reaparr/Reaparr/commit/71294153f9f9db9275d7e1f9fda98e5098f60693))
* **WebAPI:** Reserve servers while download jobs prepare ([4104cb3](https://github.com/Reaparr/Reaparr/commit/4104cb3c4c971824889c2e21ae454cae55038b77))
* **WebAPI:** Resolve local parent GUIDs when rating keys are missing ([bbe9c02](https://github.com/Reaparr/Reaparr/commit/bbe9c0282a9e1b3c7a9074f4c49686c2b8379087))
* **Web-UI:** Resolve photo layout lint failures ([b8be8d6](https://github.com/Reaparr/Reaparr/commit/b8be8d6754c74035c63f073eef17fd3c6830227c))
* **Web-UI:** Respect download snapshot sequence watermarks ([ac60156](https://github.com/Reaparr/Reaparr/commit/ac601565264030cdae3a070e52b915a35aeaa9f9))
* **Web-UI:** Respect mixed music download confirmations ([a579961](https://github.com/Reaparr/Reaparr/commit/a579961c327c9b1505572a06fb8336944276a193))
* **Web-UI:** Restore directory browser keyboard focus ([8b10c5f](https://github.com/Reaparr/Reaparr/commit/8b10c5f09bb663956a0a8c03d5768b76d937c244))
* **Web-UI:** Restore notification history after reconnect ([ecda170](https://github.com/Reaparr/Reaparr/commit/ecda170a7a1d77d7ef3453f13be04ef4909eabf8))
* **Web-UI:** Restore photo surface typing after reconciliation ([40fe013](https://github.com/Reaparr/Reaparr/commit/40fe013afec66ba84c5505edb211e2bbe93f25a4))
* **WebAPI:** Restore Plex SDK HTML error compatibility ([64e8cdc](https://github.com/Reaparr/Reaparr/commit/64e8cdc3d2d14f1e1046d111f4505d7a84b7e438))
* **WebAPI:** Restore scheduled media snapshot rebuilds ([ffc1d90](https://github.com/Reaparr/Reaparr/commit/ffc1d9040f6ee5262fc85f4a4ee2c33b0ecc74f9))
* **WebAPI:** Retain delayed retries for failed move jobs ([303265e](https://github.com/Reaparr/Reaparr/commit/303265eddf28a3a6f901aa8d00f94f5b2470870f))
* **WebAPI:** Retain failed media families in follow-up rebuilds ([23a9da0](https://github.com/Reaparr/Reaparr/commit/23a9da04a3b0d35d5748a039f213e863b261c73a))
* **Web-UI:** Retain selected identities across forced photo refreshes ([2dc33d7](https://github.com/Reaparr/Reaparr/commit/2dc33d70149cc4ddcae70984dfe98e13f26d4f82))
* **WebAPI:** Return library after unchanged music refresh ([457549c](https://github.com/Reaparr/Reaparr/commit/457549c98afd12c47a34223fa5a5e01e0cf082f9))
* **WebAPI:** Return the recognized torrent-add failure marker ([0dbd267](https://github.com/Reaparr/Reaparr/commit/0dbd2672b8d2ae1372aee90ef1e3e2f8fa568ef1))
* **WebAPI:** Return torrent failure when uploaded media was removed ([cc5d04c](https://github.com/Reaparr/Reaparr/commit/cc5d04c2a8b76197816944e5daffc14c601741e7))
* **WebAPI:** Revoke stale authentication cookies after credential changes ([a90a374](https://github.com/Reaparr/Reaparr/commit/a90a374e67a16560223ae3da2ed800347cc93a9c))
* **WebAPI:** Run host cleanup before desktop update exit ([22674ad](https://github.com/Reaparr/Reaparr/commit/22674ad31c26375722b2e699cee96142089022fd))
* **WebAPI:** Run Qodana with the Community .NET linter ([85ae039](https://github.com/Reaparr/Reaparr/commit/85ae039da60baaf5714cea79585f93ea1a0eca60))
* **WebAPI:** Scope download restarts to their original Plex source ([581be3b](https://github.com/Reaparr/Reaparr/commit/581be3bca29959610fc33cb789a46e5948be203b))
* **Web-UI:** Scope integration requests to their dialog owner ([db4e625](https://github.com/Reaparr/Reaparr/commit/db4e6253ebc8d1e3f90ba6c99a15313fda4c2422))
* **Web-UI:** Separate metadata and media request lifetimes ([6afbc5d](https://github.com/Reaparr/Reaparr/commit/6afbc5d67f69dd6e9403bdd5fbc5167c5c9ed6e6)), closes [#4](https://github.com/Reaparr/Reaparr/issues/4) [#698](https://github.com/Reaparr/Reaparr/issues/698)
* **Web-UI:** Separate overview totals from loaded page counts ([0f3fd59](https://github.com/Reaparr/Reaparr/commit/0f3fd59f4ac33fc43e1df12c5ddd82fce4c8e2bc))
* **WebAPI:** Serialize photo asset kinds as documented strings ([042d838](https://github.com/Reaparr/Reaparr/commit/042d838954f383c3b2886d51ce68d9cabe39c09d))
* **WebAPI:** Share log event identity between history and live delivery ([4219c24](https://github.com/Reaparr/Reaparr/commit/4219c24234ec8d69d6abbe035b0224a0eb85e9f1))
* **Web-UI:** Share sort metadata before combined media refresh ([1c84a2f](https://github.com/Reaparr/Reaparr/commit/1c84a2fe598fae631a0149a29205b3ae864a90a2))
* **Web-UI:** Show inline verification failure before retry ([87900c7](https://github.com/Reaparr/Reaparr/commit/87900c7b860f3020ff45a19dc417f412582890b6))
* **Web-UI:** Show Plex last-seen date and time ([5983f44](https://github.com/Reaparr/Reaparr/commit/5983f44057ffa89a9b5fce8912119fb7ae162515))
* **Web-UI:** Simplify photo poster labels and folder controls ([511cecc](https://github.com/Reaparr/Reaparr/commit/511cecc25299e305a4841f26cc9c84c045acc296))
* **Web-UI:** Size photo previews for the current viewport ([db2d931](https://github.com/Reaparr/Reaparr/commit/db2d931acbd70703bb4cf3b2be1ec1174cba0c3f))
* **WebAPI:** Skip empty library comparison invalidation ([38f4256](https://github.com/Reaparr/Reaparr/commit/38f4256b1b84a537a7fc3cfe127fc160b15497df))
* **WebAPI:** Skip existing episode parts during task generation ([dca094f](https://github.com/Reaparr/Reaparr/commit/dca094ffa90f83ad0feb3198b8946ab5b8dabf9b))
* **WebAPI:** Skip no-op database migrations ([0438a70](https://github.com/Reaparr/Reaparr/commit/0438a705828eeaba68b54bb3f69ff70ead989b41))
* **WebAPI:** Specify the solution for Qodana analysis ([b524c49](https://github.com/Reaparr/Reaparr/commit/b524c49f0f36d75c74b080bb82a2ecfd9db47a30))
* **WebAPI:** Split Cypress tests across four workers ([bd1cabb](https://github.com/Reaparr/Reaparr/commit/bd1cabb1ad10f92033d587961a330b92e62eb150))
* **Web-UI:** Stabilize frontend integration coverage ([70260cc](https://github.com/Reaparr/Reaparr/commit/70260cc0c721e948d38fc610782d62b6f77311dd))
* **WebAPI:** Stop update checks from rebroadcasting notifications ([61747e0](https://github.com/Reaparr/Reaparr/commit/61747e00b9648736c29901564557a8d44569a85a))
* **WebAPI:** Undo newly scheduled downloads after failed switches ([77125da](https://github.com/Reaparr/Reaparr/commit/77125dae4ccfa3ff52ac4aab9b6d7f2147d05d26))
* **Web-UI:** Update Cypress action for Node 24 readiness ([fa23cc3](https://github.com/Reaparr/Reaparr/commit/fa23cc329d0b0d1d8bf9834f0902f6c7e6a184ec))
* **WebAPI:** Validate downloads against transfer size ([03fdf40](https://github.com/Reaparr/Reaparr/commit/03fdf404a2cb737139de251d9524a20aac18584a))
* **WebAPI:** Validate existing file sizes before completing moves ([4278e9a](https://github.com/Reaparr/Reaparr/commit/4278e9ab8e72bafd36b83352ddc510b3995ec952))
* **WebAPI:** Validate partial artifacts before resuming downloads ([5f5bbed](https://github.com/Reaparr/Reaparr/commit/5f5bbedf7697a83c36b8e179f2b43a772522bdc4))
* **WebAPI:** Validate passwords before changing usernames ([8b97561](https://github.com/Reaparr/Reaparr/commit/8b97561eea9dd997ce1173747d59bff77fd59533))
* **WebAPI:** Validate torrent source identity before creating downloads ([4861870](https://github.com/Reaparr/Reaparr/commit/48618705b230604def2f9e9a9a98914d76235899))
* **WebAPI:** Wake download queue when retry cooldown expires ([7d56c73](https://github.com/Reaparr/Reaparr/commit/7d56c7389040a72c16292fbc0623ac67ff4d70e6))


### Features

* **WebAPI:** Add database migration progress logging ([70df793](https://github.com/Reaparr/Reaparr/commit/70df793be62428c10e170ee7e4b7ebc83a8c6d27))
* **Web-UI:** Add fullscreen photo Dock and wheel zoom controls ([c0167b9](https://github.com/Reaparr/Reaparr/commit/c0167b997950b786d8eb0f40918f23d8309b43bb))
* **Web-UI:** Add media comparison details and error handling ([0c02c4b](https://github.com/Reaparr/Reaparr/commit/0c02c4b963e08c77b89b4f986e1d5dc315eacdf6))
* **WebAPI:** Add support for additional download task types in processing ([dd8bbcb](https://github.com/Reaparr/Reaparr/commit/dd8bbcbcc1daae2c5265f78aaa0c4fa67da20e0b))
* **Web-UI:** Add support for music, photos, and other videos folder paths ([177cf5b](https://github.com/Reaparr/Reaparr/commit/177cf5baa8b6b6d6b8155fb5c3e7d35858e94292))
* **WebAPI:** Add unmapped-only filter for photo assets query ([7033d45](https://github.com/Reaparr/Reaparr/commit/7033d4552029a6d8cc4510bc4ca70f5ca480772e))
* **Web-UI:** Enhance download management with original media selection ([53cbb4d](https://github.com/Reaparr/Reaparr/commit/53cbb4d396e70113012009e826ad707a83e20a0d))
* **Web-UI:** Enhance library sync job handling and UI feedback when a Library is already syncing ([3183f55](https://github.com/Reaparr/Reaparr/commit/3183f553b68513f998080a9b7733687f4791894a))
* **Web-UI:** Enhance media confirmation settings for music and photos ([c251e3e](https://github.com/Reaparr/Reaparr/commit/c251e3ec55a3d015fae574c85459e2d8bb2fba5a))
* **WebAPI:** Enhance user settings management with additional confirmation options ([104ad08](https://github.com/Reaparr/Reaparr/commit/104ad08ce4a869f6fc41b8c56869940e64ea2a7a))
* **WebAPI:** Implement end-to-end photo browsing ([c669379](https://github.com/Reaparr/Reaparr/commit/c669379a98651573314441967f75398113c4ba1f))
* **WebAPI:** Implement GetPhotoAssetImage endpoint for streaming photo assets ([94858f7](https://github.com/Reaparr/Reaparr/commit/94858f709dbce805afe3359bf31521cea8b0fa04))
* **Web-UI:** Implement media overview for music and photos ([3a3d8d1](https://github.com/Reaparr/Reaparr/commit/3a3d8d157a93f02a185ba56a1f37500f127f74e6))
* **WebAPI:** Implement music library comparison functionality ([3c66600](https://github.com/Reaparr/Reaparr/commit/3c666006c561e5cea23c2473b348791b290728e5))
* **WebAPI:** Implement music library comparison functionality ([1f7023e](https://github.com/Reaparr/Reaparr/commit/1f7023ec9a81b25fc33ad19dd759ba6e195a2607))
* **WebAPI:** Implement recursive photo folder resolution and browsing logic ([e21ef6e](https://github.com/Reaparr/Reaparr/commit/e21ef6e17d02ceb41f9186c25852bf5d20a0b44a))
* **WebAPI:** Implement telemetry configuration and integration ([9f48b64](https://github.com/Reaparr/Reaparr/commit/9f48b641598aca114de4ef87a69afcf54248823d))
* **Web-UI:** Improve account dialog accessibility and layout responsiveness ([6fd9f34](https://github.com/Reaparr/Reaparr/commit/6fd9f34ed3f57eab5f11046b7d7b46ebcfc6609d))
* **Web-UI:** Integrate photo browsing functionality ([b2d2006](https://github.com/Reaparr/Reaparr/commit/b2d2006f1d058dbe06e7ed6a8acfcb06efd09276))
* **Web-UI:** Show progress during directory navigation ([b755ffe](https://github.com/Reaparr/Reaparr/commit/b755ffeb5b914199653c353e3eacb4c6649112f0))
* **WebAPI:** The library sync totals shown and ETA are now much more accurate ([1949df7](https://github.com/Reaparr/Reaparr/commit/1949df7701472c3fc6ecb60e6c8189ae942a77b9))


### Performance Improvements

* **Application:** Advance library sync queue once on completion ([96f62bc](https://github.com/Reaparr/Reaparr/commit/96f62bca53efb7c2455a0986d3d27a3b1c43f18e))
* **WebAPI:** Batch duplicate movie download lookups ([919db97](https://github.com/Reaparr/Reaparr/commit/919db971d22d9d7f0ad5fb846b9f6b3259d48c97))
* **WebAPI:** Batch library refresh identity and ownership reads ([cd79866](https://github.com/Reaparr/Reaparr/commit/cd79866988fa45e4fff5f928c8a3427c98009506))
* **WebAPI:** Batch photo folder total requests ([6a2d8b5](https://github.com/Reaparr/Reaparr/commit/6a2d8b5126d90c54f8b56ebf83a9d2310c3cc3c1))
* **Web-UI:** Cache photo folder and album navigation results ([7825ce4](https://github.com/Reaparr/Reaparr/commit/7825ce4a44d3c89071ea4af993f4587ee8328691))
* **WebAPI:** Defer desktop release notes until an update is available ([6ed5788](https://github.com/Reaparr/Reaparr/commit/6ed5788bcd89354b7b7461b7ef20ea0b71e9bcb9))
* **Web-UI:** Enhance download table rendering and state management making download updates much faster ([9ebaaa2](https://github.com/Reaparr/Reaparr/commit/9ebaaa2dd2bc58d42aaaaa2be845edc812b6646b))
* **Web-UI:** Filter access history without redundant reloads ([291566b](https://github.com/Reaparr/Reaparr/commit/291566be0a221152597c86f7796363d27714a0c7))
* **WebAPI:** Filter excluded directories before permission probes ([6cdc181](https://github.com/Reaparr/Reaparr/commit/6cdc18124757910c24876adc4f8fdba3b446405c))
* **WebAPI:** Filter requested torrent hashes before loading tasks ([bb1bd52](https://github.com/Reaparr/Reaparr/commit/bb1bd52a6e334fc591b3811910671c7b800b35d3))
* **Web-UI:** Preload visible photos for fullscreen viewing ([a862057](https://github.com/Reaparr/Reaparr/commit/a8620578cf9d629fc46f9f5e155e356159681517))
* **WebAPI:** Remove unused media detail connection lookups ([ad78645](https://github.com/Reaparr/Reaparr/commit/ad78645eb7075fed5b38070d4fba0c9c3fd89b89))
* **WebAPI:** Remove unused media detail connection reads ([0db41d2](https://github.com/Reaparr/Reaparr/commit/0db41d2050f75a7fe801f6175b673a258637c223))
* **WebAPI:** Reuse captured executing download payloads ([343b020](https://github.com/Reaparr/Reaparr/commit/343b020652f1fe680289c3c6f1a584f6d6be8bbd))
* **WebAPI:** Reuse persisted photo totals and consolidate aggregates ([8f18713](https://github.com/Reaparr/Reaparr/commit/8f18713a64ef0b42332c9b0d4189b8631569f8c3))
* **WebAPI:** Reuse preloaded server connections for selection ([e07c9e6](https://github.com/Reaparr/Reaparr/commit/e07c9e60f2b55f42911754cb5b4620b48f2d7a1d))
* **WebAPI:** Reuse unchanged music comparison scopes ([e249a8c](https://github.com/Reaparr/Reaparr/commit/e249a8c0347b106c06c304ec198108883248d3b5))
* **WebAPI:** Skip unrelated mount probes for directory lookups ([eb86f57](https://github.com/Reaparr/Reaparr/commit/eb86f5707d161f2cbcde6d8f68d9e95abfbabeae))
* **Web-UI:** Supersede stale library queue snapshots ([14f9957](https://github.com/Reaparr/Reaparr/commit/14f99572436902fa66f5afe8b71e45eb94f3c310)), closes [#3](https://github.com/Reaparr/Reaparr/issues/3)

# [0.41.0-dev.12](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.11...v0.41.0-dev.12) (2026-11-18)


### Bug Fixes

* ensure verify-release job runs before parallel uploads ([dc8233f](https://github.com/Reaparr/Reaparr/commit/dc8233fd0edbaf23cbc9b5b203bd1b45ffd99c90))

# [0.41.0-dev.11](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.10...v0.41.0-dev.11) (2026-11-17)


### Bug Fixes

* **WebAPI:** Address downloader review findings and regression coverage ([f33e1f4](https://github.com/Reaparr/Reaparr/commit/f33e1f49d6a49a09d62fa80b6659808af087f3ca))
* **WebAPI:** Await complete Seq export in SignalR regression ([1216d30](https://github.com/Reaparr/Reaparr/commit/1216d30d82144deb0e42ac55928df6b93458e91c))
* **WebAPI:** Await persisted library refresh convergence ([b1d3c9f](https://github.com/Reaparr/Reaparr/commit/b1d3c9fb7e730e731a8ab3a1f8ef5e1185107ee4))
* **WebAPI:** Block active content in proxied Plex image responses ([2269299](https://github.com/Reaparr/Reaparr/commit/226929998ec51d67ab19f3dde0a3966cd62125a6))
* **WebAPI:** Bound test pipeline and shard Cypress locally ([0c97d3c](https://github.com/Reaparr/Reaparr/commit/0c97d3cd57dae98cda7f030626a9b78dc9f77645))
* **WebAPI:** Configure logging sinks independently of telemetry ([9bdb2e9](https://github.com/Reaparr/Reaparr/commit/9bdb2e9127b4fa0b563570ae5db6d56aeeb254e9))
* **Web-UI:** Correct directory browser lint indentation ([9497035](https://github.com/Reaparr/Reaparr/commit/949703562d3fc05813a262bc8e60082689a340a3))
* **WebAPI:** Disable forwarded headers when the proxy allowlist has no valid entries ([1eefa70](https://github.com/Reaparr/Reaparr/commit/1eefa70eff6ffad96abb5fc69238632157b7d0f8))
* **WebAPI:** Distinguish HTTP interruptions from storage failures ([c4a94a0](https://github.com/Reaparr/Reaparr/commit/c4a94a003eecc4f586851a73896043e77b425467))
* **Web-UI:** Enable keyboard directory navigation ([8c7e033](https://github.com/Reaparr/Reaparr/commit/8c7e033299c167307cb1eb39373818f9926ee558))
* **WebAPI:** Exclude disabled libraries from sync recovery ([9920ef5](https://github.com/Reaparr/Reaparr/commit/9920ef5d98b454bf47dda9f4277afe00c28f4275))
* **WebAPI:** Gate desktop initialization on instance ownership ([aab653a](https://github.com/Reaparr/Reaparr/commit/aab653a1c88baa27abd49d1b3154a895db50430d))
* **Web-UI:** Handle confirm button keyboard activation ([4701417](https://github.com/Reaparr/Reaparr/commit/470141722cd33bd19b1af412601994e66164bf81))
* **Web-UI:** Handle directory navigation keyboard events ([8524cda](https://github.com/Reaparr/Reaparr/commit/8524cda57f98f7ffaa9e7ffb15279cdf3b5e70d1))
* **WebAPI:** Harden authentication, image responses and release credentials ([#719](https://github.com/Reaparr/Reaparr/issues/719)) ([9429846](https://github.com/Reaparr/Reaparr/commit/942984600ea2b99023819a57275d3adee7123eef))
* **WebAPI:** Hide explicit media from disabled servers ([ef1be32](https://github.com/Reaparr/Reaparr/commit/ef1be32d66bddb2f9e2c056882d794244c3c41e5))
* **WebAPI:** Improve reliability, update handling and UI workflows ([#713](https://github.com/Reaparr/Reaparr/issues/713)) ([8659b1d](https://github.com/Reaparr/Reaparr/commit/8659b1deaaf9a1dac2526729a053ba3304136e2b))
* **WebAPI:** Initialize integration test culture invariantly ([fe729c8](https://github.com/Reaparr/Reaparr/commit/fe729c871c35b1d42a1f395ae89956e26d1bcfa5))
* **WebAPI:** Invalidate connection health when its URL changes ([e12ca51](https://github.com/Reaparr/Reaparr/commit/e12ca517bb44720dfa9d898d87acfc0c2279a6ec))
* **WebAPI:** Keep authenticated thumbnails out of shared caches ([d401fb2](https://github.com/Reaparr/Reaparr/commit/d401fb2373490bfd824731907b8c67de7412a7be))
* **Web-UI:** Keep destination selection available after preview failure ([b50e132](https://github.com/Reaparr/Reaparr/commit/b50e132e4e7e9630f0a3acd1823968ee24b920b6))
* **Web-UI:** Keep download details scoped to each dialog opening ([6f2b238](https://github.com/Reaparr/Reaparr/commit/6f2b238544a76931d991e13de2b285261f82acdb))
* **Web-UI:** Keep viewport test resize handlers synchronous ([da6653d](https://github.com/Reaparr/Reaparr/commit/da6653d92b959a952b3f2367433f9b23d413a5c1))
* **WebAPI:** Limit pipeline deadline to test jobs ([272d8dc](https://github.com/Reaparr/Reaparr/commit/272d8dccf0e2feaf2175e2048c74d79ce57aa5ef))
* **WebAPI:** Limit publishing credentials to semantic release steps ([bed0c75](https://github.com/Reaparr/Reaparr/commit/bed0c754d3005ffad977e5cdcba41545fdd65f6e))
* **WebAPI:** Log truthful desktop dry-run plans ([e0910a4](https://github.com/Reaparr/Reaparr/commit/e0910a4469d71d6e153b79fcc455b3f561a27f31))
* **WebAPI:** Log truthful desktop dry-run plans ([9001165](https://github.com/Reaparr/Reaparr/commit/900116519a1d2f78305e3d0df1582f1bb0030110))
* **WebAPI:** Match daily episode searches by air date ([7eb19b2](https://github.com/Reaparr/Reaparr/commit/7eb19b22d22d79ba57b6a422be0a9064ede1e820))
* **WebAPI:** Match daily episode searches by air date ([011ce32](https://github.com/Reaparr/Reaparr/commit/011ce32b9be9eee01f89d5c1fa4c65b5f3928c25))
* **WebAPI:** Match daily episode searches by air date ([2fb1ad6](https://github.com/Reaparr/Reaparr/commit/2fb1ad648d805cfe281040a18e7bfdd68651e810))
* **Web-UI:** Name the download log toolbar controls ([8ee8afd](https://github.com/Reaparr/Reaparr/commit/8ee8afd3d7dc8f83906e71f26ab7cd8836273067))
* **WebAPI:** Normalize media search queries consistently ([47736bb](https://github.com/Reaparr/Reaparr/commit/47736bb891c33b022aaa03fd98e16fb133400fed))
* **WebAPI:** Persist the submitted disclaimer choice ([046b329](https://github.com/Reaparr/Reaparr/commit/046b329453e35719175e091193700c07bfa17943))
* **Web-UI:** Preserve account dialog ownership during saves ([3b7502e](https://github.com/Reaparr/Reaparr/commit/3b7502eb74abc3bb26aa973893a727a7f3c452c0))
* **WebAPI:** Preserve DASH cancellation result ([4fff125](https://github.com/Reaparr/Reaparr/commit/4fff1257060e037c1a5d511bfb7ce6edf4a1cc3c))
* **WebAPI:** Preserve explicit season zero in Torznab searches ([6dd43e7](https://github.com/Reaparr/Reaparr/commit/6dd43e75503b0c26474622f2cdc4ed7a952a3a9b))
* **WebAPI:** Preserve logger lifecycle and existing sinks ([6906137](https://github.com/Reaparr/Reaparr/commit/690613751a644e0d30125cc9be3e78ead50006b4))
* **Web-UI:** Preserve notification recovery and directory focus ([6304543](https://github.com/Reaparr/Reaparr/commit/630454309dea39c700aea816bf758061c41b23c5))
* **WebAPI:** Preserve per-track music download placement ([df93325](https://github.com/Reaparr/Reaparr/commit/df933257a62b7a4c569560c987928f5e0cbba437))
* **WebAPI:** Preserve queue admission ownership ([03f929f](https://github.com/Reaparr/Reaparr/commit/03f929f2756b76ddc9f4d6026e5aa2aacb29b8e0))
* **data:** prevent music comparison inspection stalls ([7374c38](https://github.com/Reaparr/Reaparr/commit/7374c3817c38e62b20a83efa800d96452b09dc68))
* **WebAPI:** Prevent sync execution for disabled servers ([f1228e9](https://github.com/Reaparr/Reaparr/commit/f1228e983da30eb114c277e5bf72e380e61f2993))
* **WebAPI:** Read all GitHub release pages ([e417a53](https://github.com/Reaparr/Reaparr/commit/e417a53c21f0668efdbac206c555c487dcc1c734))
* **WebAPI:** Recheck connections within status persistence transaction ([20fbd75](https://github.com/Reaparr/Reaparr/commit/20fbd75c47f15856978e5db40384758cb1531861))
* **WebAPI:** Reconcile removed connections during server health checks ([617d4d0](https://github.com/Reaparr/Reaparr/commit/617d4d07b957990c1bd3cbd88eb2dedb0beb3d16))
* **Web-UI:** Restore directory browser keyboard focus ([8b10c5f](https://github.com/Reaparr/Reaparr/commit/8b10c5f09bb663956a0a8c03d5768b76d937c244))
* **Web-UI:** Restore notification history after reconnect ([ecda170](https://github.com/Reaparr/Reaparr/commit/ecda170a7a1d77d7ef3453f13be04ef4909eabf8))
* **WebAPI:** Restore Plex SDK HTML error compatibility ([64e8cdc](https://github.com/Reaparr/Reaparr/commit/64e8cdc3d2d14f1e1046d111f4505d7a84b7e438))
* **WebAPI:** Revoke stale authentication cookies after credential changes ([a90a374](https://github.com/Reaparr/Reaparr/commit/a90a374e67a16560223ae3da2ed800347cc93a9c))
* **WebAPI:** Skip no-op database migrations ([0438a70](https://github.com/Reaparr/Reaparr/commit/0438a705828eeaba68b54bb3f69ff70ead989b41))
* **WebAPI:** Split Cypress tests across four workers ([bd1cabb](https://github.com/Reaparr/Reaparr/commit/bd1cabb1ad10f92033d587961a330b92e62eb150))
* **WebAPI:** Wake download queue when retry cooldown expires ([7d56c73](https://github.com/Reaparr/Reaparr/commit/7d56c7389040a72c16292fbc0623ac67ff4d70e6))


### Features

* **WebAPI:** Add database migration progress logging ([70df793](https://github.com/Reaparr/Reaparr/commit/70df793be62428c10e170ee7e4b7ebc83a8c6d27))
* **WebAPI:** Implement telemetry configuration and integration ([9f48b64](https://github.com/Reaparr/Reaparr/commit/9f48b641598aca114de4ef87a69afcf54248823d))


### Performance Improvements

* **WebAPI:** Defer desktop release notes until an update is available ([6ed5788](https://github.com/Reaparr/Reaparr/commit/6ed5788bcd89354b7b7461b7ef20ea0b71e9bcb9))
* **Web-UI:** Filter access history without redundant reloads ([291566b](https://github.com/Reaparr/Reaparr/commit/291566be0a221152597c86f7796363d27714a0c7))
* **WebAPI:** Filter excluded directories before permission probes ([6cdc181](https://github.com/Reaparr/Reaparr/commit/6cdc18124757910c24876adc4f8fdba3b446405c))
* **WebAPI:** Remove unused media detail connection reads ([0db41d2](https://github.com/Reaparr/Reaparr/commit/0db41d2050f75a7fe801f6175b673a258637c223))

# [0.41.0-dev.10](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.9...v0.41.0-dev.10) (2026-11-01)


### Bug Fixes

* **Web-UI:** Accept only current directory lookup results ([4dd78af](https://github.com/Reaparr/Reaparr/commit/4dd78affcad5561f16aad53c4ac4e60bf50b788b))
* **Web-UI:** Align download requests with current API contracts ([75c825c](https://github.com/Reaparr/Reaparr/commit/75c825c33a5e4d1e23c053fbb17ab9f4e63958d7))
* **Web-UI:** Apply the first server connection check status ([0f79b15](https://github.com/Reaparr/Reaparr/commit/0f79b15509b6a0718d4ae3d1e602ce61c4d33b01))
* **Web-UI:** Cancel pending photo selection when clearing ([59a94dc](https://github.com/Reaparr/Reaparr/commit/59a94dc1068d519c3028fdad6609081099cf2d47))
* **Web-UI:** Cancel stale session layout callbacks ([21472ce](https://github.com/Reaparr/Reaparr/commit/21472ce5836c1e4181a22185346300309623aafc))
* **WebAPI:** Clean default desktop artifacts while preserving publish output ([079e531](https://github.com/Reaparr/Reaparr/commit/079e53170f1d18d900f359c15cd09ad5cb443d36))
* **Web-UI:** Clear expired sessions and cancel stale requests ([6cd67e6](https://github.com/Reaparr/Reaparr/commit/6cd67e6e8e7f2cbe185cbb56bb0e38ad52744186))
* **Web-UI:** Display the authoritative update target version ([8122469](https://github.com/Reaparr/Reaparr/commit/812246904f1e5884fada69b2ca07c4cfa61eda4f))
* **WebAPI:** Handle relaunch signals in browser-only desktop mode ([70a7b7d](https://github.com/Reaparr/Reaparr/commit/70a7b7dab20587a03ed6e70d08133d79834ef7ff))
* **Web-UI:** Keep aggregate artist quality labels informational ([c5501d9](https://github.com/Reaparr/Reaparr/commit/c5501d9b7ddf44c26640dcc5fdea4cddd6d16c44))
* **Web-UI:** Lock credential fields during load and save ([4566b5d](https://github.com/Reaparr/Reaparr/commit/4566b5d224a8fc2e517913fcb24853dd26d3c3ab))
* **WebAPI:** Open the development UI in browser-only desktop mode ([423b482](https://github.com/Reaparr/Reaparr/commit/423b482109f4ab3f080402202e43e791d0d7a27d))
* **WebAPI:** Order download snapshots with patch publication ([67934d2](https://github.com/Reaparr/Reaparr/commit/67934d26d80d120d8a45533793527b5af1a80981))
* **WebAPI:** Preserve assigned and default folder roles ([9c133e7](https://github.com/Reaparr/Reaparr/commit/9c133e7477e2858798a016ab7fdda6df348bc57d))
* **WebAPI:** Preserve desktop restore control during publish ([6703e6f](https://github.com/Reaparr/Reaparr/commit/6703e6fc959e281df9e4b8c0fa5f7714f8cd52bd))
* **Web-UI:** Preserve failed download action results ([867fe25](https://github.com/Reaparr/Reaparr/commit/867fe25d4305b27e7cd16bbd5384ef96e2b82a8f))
* **Web-UI:** Preserve photo inspector membership pages ([c509a0b](https://github.com/Reaparr/Reaparr/commit/c509a0bd28ee2b8138842d214836ccb5f50b3be0))
* **Web-UI:** Preserve the session when logout fails ([8f9228b](https://github.com/Reaparr/Reaparr/commit/8f9228b4ec35a2952203899f14e1e29df35e4e81))
* **Web-UI:** Prevent overlapping login attempts ([879eff2](https://github.com/Reaparr/Reaparr/commit/879eff2e636cd87bde17c14a6571bac6cbddce0d))
* **WebAPI:** Read complete desktop relaunch signals ([c513674](https://github.com/Reaparr/Reaparr/commit/c5136745924a160d4731f815f63f5e479fc5116f))
* **WebAPI:** Recalculate scheduled shares after cap changes ([ae2d9c2](https://github.com/Reaparr/Reaparr/commit/ae2d9c29aadf5b8ae32a418712b004ffc366fc03))
* **Web-UI:** Reconcile downloads after reconnecting ([a1fd301](https://github.com/Reaparr/Reaparr/commit/a1fd3010e0b593811c9cbaffc80cc514a4f50df3))
* **WebAPI:** Recover interrupted download restarts safely ([3c1b8e3](https://github.com/Reaparr/Reaparr/commit/3c1b8e30a2d068c7a4bcec02e747a83274f3319f))
* **Web-UI:** Recover music Back navigation from invalid library IDs ([fe362d7](https://github.com/Reaparr/Reaparr/commit/fe362d70eec6bf56f6d0f506e2febe9336b68dbf))
* **WebAPI:** Refresh download clients after bulk clearing ([b4f184b](https://github.com/Reaparr/Reaparr/commit/b4f184b22a2d622b83200a0be64f50c6ebdfb7ca))
* **WebAPI:** Reject ambiguous packaged AppImage launches ([228c1fd](https://github.com/Reaparr/Reaparr/commit/228c1fdf6f081b3b262d5cd80bf0c46851cef4d7))
* **Web-UI:** Render membership-scoped photo album assets ([34ee43e](https://github.com/Reaparr/Reaparr/commit/34ee43e72a751ac1c648576f46a914d7b2a825c5))
* **Web-UI:** Respect download snapshot sequence watermarks ([ac60156](https://github.com/Reaparr/Reaparr/commit/ac601565264030cdae3a070e52b915a35aeaa9f9))
* **Web-UI:** Respect mixed music download confirmations ([a579961](https://github.com/Reaparr/Reaparr/commit/a579961c327c9b1505572a06fb8336944276a193))
* **WebAPI:** Run host cleanup before desktop update exit ([22674ad](https://github.com/Reaparr/Reaparr/commit/22674ad31c26375722b2e699cee96142089022fd))


### Features

* **Web-UI:** Show progress during directory navigation ([b755ffe](https://github.com/Reaparr/Reaparr/commit/b755ffeb5b914199653c353e3eacb4c6649112f0))


### Performance Improvements

* **Application:** Advance library sync queue once on completion ([96f62bc](https://github.com/Reaparr/Reaparr/commit/96f62bca53efb7c2455a0986d3d27a3b1c43f18e))
* **WebAPI:** Filter requested torrent hashes before loading tasks ([bb1bd52](https://github.com/Reaparr/Reaparr/commit/bb1bd52a6e334fc591b3811910671c7b800b35d3))
* **WebAPI:** Reuse captured executing download payloads ([343b020](https://github.com/Reaparr/Reaparr/commit/343b020652f1fe680289c3c6f1a584f6d6be8bbd))
* **WebAPI:** Reuse preloaded server connections for selection ([e07c9e6](https://github.com/Reaparr/Reaparr/commit/e07c9e60f2b55f42911754cb5b4620b48f2d7a1d))
* **WebAPI:** Skip unrelated mount probes for directory lookups ([eb86f57](https://github.com/Reaparr/Reaparr/commit/eb86f5707d161f2cbcde6d8f68d9e95abfbabeae))

# [0.41.0-dev.9](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.8...v0.41.0-dev.9) (2026-10-31)


### Bug Fixes

* **WebAPI:** Convert photo previews without native dimensions ([9664ec3](https://github.com/Reaparr/Reaparr/commit/9664ec322cdfbc1b3b7da158a6fe723486be6f90))
* **Web-UI:** Ignore superseded initialization status emissions ([558ce1c](https://github.com/Reaparr/Reaparr/commit/558ce1c65b2f34d6561627e7601093272937e9f8))
* **WebAPI:** Include stale libraries in active comparison checks ([fd4fe57](https://github.com/Reaparr/Reaparr/commit/fd4fe570b4f6ccc9535f018c38026efbbf159128))
* **WebAPI:** Invalidate comparison scopes for forced library syncs ([8cb8466](https://github.com/Reaparr/Reaparr/commit/8cb84662c7e56f8981dbc33e1eaf49ae17e6e015))
* **Web-UI:** Keep mobile poster menus measurable in Firefox ([6ce4118](https://github.com/Reaparr/Reaparr/commit/6ce4118c42aa3551a40bfe23c94c8339478726d0))
* **WebAPI:** Keep ownership updates valid for non-comparable libraries ([4233a8c](https://github.com/Reaparr/Reaparr/commit/4233a8ce8ee419b2c2b5c7d1942f91a952dd2314))
* **Web-UI:** Localize the comparison-state sort option ([fe02ec6](https://github.com/Reaparr/Reaparr/commit/fe02ec698a33a2d4c005f59bba9a0f8765ff31a6))
* **WebAPI:** Make download previews independent of existing tasks ([1ca655a](https://github.com/Reaparr/Reaparr/commit/1ca655a6983b98c7504a0a6328ecdd220ec005ef))
* **Web-UI:** Preserve legacy descending title routes ([313026d](https://github.com/Reaparr/Reaparr/commit/313026de04ba44aa94d62e78c1a5c9767876e4a7))
* **WebAPI:** Preserve music refresh cancellation without false errors ([9dd9b35](https://github.com/Reaparr/Reaparr/commit/9dd9b35990cebd71b8f10f9cd64497868220364a))
* **Web-UI:** Preserve pending photo navigation during resize ([b10d0f2](https://github.com/Reaparr/Reaparr/commit/b10d0f2b54fd7554ff1016c2d49a632b5aa24b74))
* **WebAPI:** Preserve resolution labels in comparison navigation ([19bb118](https://github.com/Reaparr/Reaparr/commit/19bb118155a310e71f7bbab13eb35d38870a55f6))
* **WebAPI:** Recover music comparisons after interrupted invalidation ([e50ae6c](https://github.com/Reaparr/Reaparr/commit/e50ae6c67220c2badf90e7af60c7b4c3e263e5ad))
* **Web-UI:** Repair CI lint and component test contracts ([841d854](https://github.com/Reaparr/Reaparr/commit/841d854adb64eb3224fe40c93cc74bcd73b50d37))
* **Web-UI:** Report photo select-all metadata failures ([a44f148](https://github.com/Reaparr/Reaparr/commit/a44f148ae0b2f3a47da7246acbbfcfcef52d3ab1))
* **Web-UI:** Restore photo surface typing after reconciliation ([40fe013](https://github.com/Reaparr/Reaparr/commit/40fe013afec66ba84c5505edb211e2bbe93f25a4))
* **WebAPI:** Restore scheduled media snapshot rebuilds ([ffc1d90](https://github.com/Reaparr/Reaparr/commit/ffc1d9040f6ee5262fc85f4a4ee2c33b0ecc74f9))
* **WebAPI:** Retain failed media families in follow-up rebuilds ([23a9da0](https://github.com/Reaparr/Reaparr/commit/23a9da04a3b0d35d5748a039f213e863b261c73a))
* **Web-UI:** Retain selected identities across forced photo refreshes ([2dc33d7](https://github.com/Reaparr/Reaparr/commit/2dc33d70149cc4ddcae70984dfe98e13f26d4f82))
* **WebAPI:** Return library after unchanged music refresh ([457549c](https://github.com/Reaparr/Reaparr/commit/457549c98afd12c47a34223fa5a5e01e0cf082f9))
* **Web-UI:** Share sort metadata before combined media refresh ([1c84a2f](https://github.com/Reaparr/Reaparr/commit/1c84a2fe598fae631a0149a29205b3ae864a90a2))
* **Web-UI:** Show Plex last-seen date and time ([5983f44](https://github.com/Reaparr/Reaparr/commit/5983f44057ffa89a9b5fce8912119fb7ae162515))
* **Web-UI:** Size photo previews for the current viewport ([db2d931](https://github.com/Reaparr/Reaparr/commit/db2d931acbd70703bb4cf3b2be1ec1174cba0c3f))
* **WebAPI:** Validate downloads against transfer size ([03fdf40](https://github.com/Reaparr/Reaparr/commit/03fdf404a2cb737139de251d9524a20aac18584a))


### Performance Improvements

* **WebAPI:** Batch photo folder total requests ([6a2d8b5](https://github.com/Reaparr/Reaparr/commit/6a2d8b5126d90c54f8b56ebf83a9d2310c3cc3c1))
* **WebAPI:** Remove unused media detail connection lookups ([ad78645](https://github.com/Reaparr/Reaparr/commit/ad78645eb7075fed5b38070d4fba0c9c3fd89b89))
* **WebAPI:** Reuse persisted photo totals and consolidate aggregates ([8f18713](https://github.com/Reaparr/Reaparr/commit/8f18713a64ef0b42332c9b0d4189b8631569f8c3))
* **WebAPI:** Reuse unchanged music comparison scopes ([e249a8c](https://github.com/Reaparr/Reaparr/commit/e249a8c0347b106c06c304ec198108883248d3b5))

# [0.41.0-dev.8](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.7...v0.41.0-dev.8) (2026-10-21)


### Bug Fixes

* **WebAPI:** Accept string photo selections in download previews ([bf47833](https://github.com/Reaparr/Reaparr/commit/bf478334b80d03bb3cb0e0f26743b43fa2c451aa))
* **Web-UI:** Correct photo library navigation and refresh presentation ([8a2f663](https://github.com/Reaparr/Reaparr/commit/8a2f663a05ebc46e611843b976231391d99e14b4))
* **Web-UI:** Hide the loading bar during photo folder navigation ([758e275](https://github.com/Reaparr/Reaparr/commit/758e27505a9ba96fb0123554251c8467f386d008))
* **Web-UI:** Resolve photo layout lint failures ([b8be8d6](https://github.com/Reaparr/Reaparr/commit/b8be8d6754c74035c63f073eef17fd3c6830227c))
* **WebAPI:** Serialize photo asset kinds as documented strings ([042d838](https://github.com/Reaparr/Reaparr/commit/042d838954f383c3b2886d51ce68d9cabe39c09d))
* **Web-UI:** Simplify photo poster labels and folder controls ([511cecc](https://github.com/Reaparr/Reaparr/commit/511cecc25299e305a4841f26cc9c84c045acc296))
* **Web-UI:** Update Cypress action for Node 24 readiness ([fa23cc3](https://github.com/Reaparr/Reaparr/commit/fa23cc329d0b0d1d8bf9834f0902f6c7e6a184ec))


### Features

* **Web-UI:** Add fullscreen photo Dock and wheel zoom controls ([c0167b9](https://github.com/Reaparr/Reaparr/commit/c0167b997950b786d8eb0f40918f23d8309b43bb))
* **WebAPI:** Add unmapped-only filter for photo assets query ([7033d45](https://github.com/Reaparr/Reaparr/commit/7033d4552029a6d8cc4510bc4ca70f5ca480772e))
* **WebAPI:** Implement end-to-end photo browsing ([c669379](https://github.com/Reaparr/Reaparr/commit/c669379a98651573314441967f75398113c4ba1f))
* **WebAPI:** Implement GetPhotoAssetImage endpoint for streaming photo assets ([94858f7](https://github.com/Reaparr/Reaparr/commit/94858f709dbce805afe3359bf31521cea8b0fa04))
* **WebAPI:** Implement recursive photo folder resolution and browsing logic ([e21ef6e](https://github.com/Reaparr/Reaparr/commit/e21ef6e17d02ceb41f9186c25852bf5d20a0b44a))
* **Web-UI:** Integrate photo browsing functionality ([b2d2006](https://github.com/Reaparr/Reaparr/commit/b2d2006f1d058dbe06e7ed6a8acfcb06efd09276))


### Performance Improvements

* **Web-UI:** Cache photo folder and album navigation results ([7825ce4](https://github.com/Reaparr/Reaparr/commit/7825ce4a44d3c89071ea4af993f4587ee8328691))
* **Web-UI:** Preload visible photos for fullscreen viewing ([a862057](https://github.com/Reaparr/Reaparr/commit/a8620578cf9d629fc46f9f5e155e356159681517))

# [0.41.0-dev.7](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.6...v0.41.0-dev.7) (2026-10-20)


### Bug Fixes

* **WebAPI:** Prevent Qodana from analyzing generated files ([c5d0b7d](https://github.com/Reaparr/Reaparr/commit/c5d0b7d3dc7cce4a20c0869ed4f986001db7a3f8))

# [0.41.0-dev.6](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.5...v0.41.0-dev.6) (2026-10-20)


### Bug Fixes

* **WebAPI:** Remove unsupported Community Qodana PR scan ([14e8d10](https://github.com/Reaparr/Reaparr/commit/14e8d101bff456ac19d4bfc7ac40d5ed441d7646))

# [0.41.0-dev.5](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.4...v0.41.0-dev.5) (2026-10-20)


### Bug Fixes

* **WebAPI:** Aggregate parallel library refresh results safely ([cde3c4d](https://github.com/Reaparr/Reaparr/commit/cde3c4d54fe81a84315d26e65ce1953c43975a70))
* **Web-UI:** Align overview metadata with library visibility ([136bc3e](https://github.com/Reaparr/Reaparr/commit/136bc3ecaa9dabdee131313722f052d381adfbef))
* **WebAPI:** Allow comparison invalidation after jobs disappear ([badf44c](https://github.com/Reaparr/Reaparr/commit/badf44c1d58a41db6763bc65696542eb94649e8f))
* **Web-UI:** Apply updates only after successful downloads ([d9e38dc](https://github.com/Reaparr/Reaparr/commit/d9e38dc4384b5d7446a5d3068ce0d690f87234fc))
* **WebAPI:** Authenticate trusted headers on the current request ([c115c22](https://github.com/Reaparr/Reaparr/commit/c115c22bc50b07ab1ac29fbd655f4423f873fb85))
* **WebAPI:** Await DASH terminal persistence and process shutdown ([50bacde](https://github.com/Reaparr/Reaparr/commit/50bacde402d8f05a1ac617387c2e99c891711c18))
* **WebAPI:** Change permissions from write to read for contents ([35d8f17](https://github.com/Reaparr/Reaparr/commit/35d8f1795d8125c1db239a2a2c7b59b2997b0f44))
* **WebAPI:** Check remaining disk space for resumed downloads ([320844c](https://github.com/Reaparr/Reaparr/commit/320844ce694dbedc9202f36432e06adf6a96163d))
* **WebAPI:** Classify custom LAN connections from their full URL ([bd0441f](https://github.com/Reaparr/Reaparr/commit/bd0441fdf8187198653a75d106625596225d4fcf))
* **WebAPI:** Clear previous token on failed request ([47d7c46](https://github.com/Reaparr/Reaparr/commit/47d7c46a08c7e00bf70a70586111374fa394a037))
* **Web-UI:** Clear route search when resetting media filters ([b1e2b36](https://github.com/Reaparr/Reaparr/commit/b1e2b36ec1c154146c0e6c3027bfe7acbb3b71bf))
* **Web-UI:** Close live connections before resetting a session ([cc37f5d](https://github.com/Reaparr/Reaparr/commit/cc37f5d22a39c13b872a5c2f59764ef2e0e2eba5))
* **Web-UI:** Complete logout after connection teardown fails ([9f84e96](https://github.com/Reaparr/Reaparr/commit/9f84e9685c15206fd56a18dc7d51791f9d15e37d)), closes [#2](https://github.com/Reaparr/Reaparr/issues/2)
* **WebAPI:** Continue waiting file moves after cancelled work ([97fe3b4](https://github.com/Reaparr/Reaparr/commit/97fe3b426ca21a3bceaf6bd9ffee16bd0bd346d9))
* **Web-UI:** Correct component and Cypress type contracts ([dc53639](https://github.com/Reaparr/Reaparr/commit/dc5363985d5cd4d859b5ca2b792e56fb46bc6e6e))
* **WebAPI:** Emit numeric IMDb identifiers in Torznab responses ([ee0ed94](https://github.com/Reaparr/Reaparr/commit/ee0ed94b87c02939be02830319b95f3031b6efc9))
* **WebAPI:** Exclude disabled accounts from automatic token selection ([88a55f2](https://github.com/Reaparr/Reaparr/commit/88a55f24b724049edeb30b62b5763da78e451bc9))
* **WebAPI:** Finish DASH stop after expected cancellation ([b8da336](https://github.com/Reaparr/Reaparr/commit/b8da3363a27b13231503272f526ccefbc36158b6)), closes [#18](https://github.com/Reaparr/Reaparr/issues/18)
* **WebAPI:** Generate lyrics streams in shared media fixtures ([6513b21](https://github.com/Reaparr/Reaparr/commit/6513b210f3f1943fa8a055cbf2460cd439472755))
* **Web-UI:** Ignore malformed comparison completion updates ([9a627ba](https://github.com/Reaparr/Reaparr/commit/9a627ba8055d386ffd4454d954313664e25e8a8e)), closes [#1](https://github.com/Reaparr/Reaparr/issues/1)
* **Web-UI:** Ignore obsolete media overview requests ([6d539f9](https://github.com/Reaparr/Reaparr/commit/6d539f9d8730096c4782106e345daacd9cdaf4ce))
* **WebAPI:** Invalidate connection checks without blocking configuration saves ([d04a839](https://github.com/Reaparr/Reaparr/commit/d04a839d013023caea0cee35475f1f1a26502d02))
* **WebAPI:** Isolate mixed-media progress log tracking ([e625ddb](https://github.com/Reaparr/Reaparr/commit/e625ddbd66e9898f3b50419bebb8379597cdf351))
* **Web-UI:** Keep account access histories separate ([8a03b30](https://github.com/Reaparr/Reaparr/commit/8a03b3008aafa012715142ab91afa3807a426c54))
* **WebAPI:** Keep download queue alive after individual check failures ([e9695fa](https://github.com/Reaparr/Reaparr/commit/e9695faf03e8a82fb965b6364707299aa776e50e))
* **Web-UI:** Keep failed notification actions retryable ([ab51c87](https://github.com/Reaparr/Reaparr/commit/ab51c87d9974c1144aa3c357e505879eeec2f2fb))
* **Web-UI:** Keep server dialogs open when disabling fails ([c47044c](https://github.com/Reaparr/Reaparr/commit/c47044cb5b6f44a9ceae3708d5afabb655c9650c))
* **WebAPI:** Launch the packaged Linux AppImage when requested ([ea05f64](https://github.com/Reaparr/Reaparr/commit/ea05f64dbbdac072efa6abe7f09cd108ddb10843))
* **WebAPI:** Limit move retries and require manual restart ([8ebf23b](https://github.com/Reaparr/Reaparr/commit/8ebf23b5e3d6276196067f58774f6a7c7b1ccb61)), closes [#8](https://github.com/Reaparr/Reaparr/issues/8)
* **WebAPI:** Mark unmatched empty remote shows as missing ([2f7df6f](https://github.com/Reaparr/Reaparr/commit/2f7df6f646ac05448991588c2527fd1dbcd3b5c9)), closes [#12](https://github.com/Reaparr/Reaparr/issues/12)
* **WebAPI:** Mask Plex authentication token request fields ([772e79c](https://github.com/Reaparr/Reaparr/commit/772e79c093d6b6cafe067e871d23a3e9e20a2800))
* **WebAPI:** Match TV children by Plex parent rating keys ([aeccd51](https://github.com/Reaparr/Reaparr/commit/aeccd51a92fb258adef5dfec421918386cd82702))
* **WebAPI:** Omit absent SDK union fields from mock Plex responses ([4c8f667](https://github.com/Reaparr/Reaparr/commit/4c8f66752e5befe48b3d10a55b4a99ec4903f81c))
* **WebAPI:** Persist exact DASH output size before completion ([49b0af6](https://github.com/Reaparr/Reaparr/commit/49b0af6284d76b8a37c5e26d957ee2a21916e12c)), closes [#7](https://github.com/Reaparr/Reaparr/issues/7)
* **Web-UI:** Preserve account drafts when saving fails ([7f0c362](https://github.com/Reaparr/Reaparr/commit/7f0c362a442d7cbb8a96d45d0e9a4b9aeeeabef5))
* **WebAPI:** Preserve account refresh failures in results ([f561bf8](https://github.com/Reaparr/Reaparr/commit/f561bf8b95f90cb68c6ed16add97a4c7e502eb19))
* **WebAPI:** Preserve authoritative update check failures ([6ae2890](https://github.com/Reaparr/Reaparr/commit/6ae289040bca3370728b6fb007c62faa1ae106b0))
* **WebAPI:** Preserve comparison records when scheduler deletion fails ([e03edb1](https://github.com/Reaparr/Reaparr/commit/e03edb1b430a74ef186f609676cb89b959de42df))
* **WebAPI:** Preserve current comparison state in media details ([fd30330](https://github.com/Reaparr/Reaparr/commit/fd303307ce70594190d1a35c465f0d01a30d6051))
* **WebAPI:** Preserve custom connection ownership during refresh ([9b06517](https://github.com/Reaparr/Reaparr/commit/9b06517eddd0986f29cdd44a2139e74436f8392b))
* **WebAPI:** Preserve durable progress when resuming paused moves ([1fa84a6](https://github.com/Reaparr/Reaparr/commit/1fa84a69a0b6f828713f85abffc3d0fd3cfb16a7))
* **Web-UI:** Preserve failed credential saves and editable drafts ([3c8c2ab](https://github.com/Reaparr/Reaparr/commit/3c8c2ab0ebd88f8ab4b9bbfcc31b75472e3fddf5))
* **Web-UI:** Preserve failed folder writes and dialog recovery ([ba02bbf](https://github.com/Reaparr/Reaparr/commit/ba02bbfcc713d0c39541b3aa03dbb6e473b35a3a))
* **WebAPI:** Preserve identity and persistence in login cookies ([2402445](https://github.com/Reaparr/Reaparr/commit/2402445c2d12a4a61460ad475663701b716c7a58))
* **Web-UI:** Preserve overview metadata when searches replace initialization ([e63d088](https://github.com/Reaparr/Reaparr/commit/e63d088aec242474879ac953a5c0baf46ee1490e))
* **WebAPI:** Preserve settings module subscriptions after reset ([1f18da8](https://github.com/Reaparr/Reaparr/commit/1f18da8629259e90ef8e392e7477d5ad856b854f))
* **Web-UI:** Preserve successful account deletion across refresh failures ([d65562f](https://github.com/Reaparr/Reaparr/commit/d65562fc47c72a6d98c10586477f83a910752ee8))
* **Web-UI:** Preserve token generation failures and recovery ([b9c08a9](https://github.com/Reaparr/Reaparr/commit/b9c08a985ae06b05b1d69ed1d54a91fb856baa04))
* **WebAPI:** Prevent waiting rebuilds from blocking library syncs ([a601406](https://github.com/Reaparr/Reaparr/commit/a601406cf06d4bc31f846ad279b56182f784d987))
* **WebAPI:** Propagate download scheduling failures before cooldown ([2e0e37e](https://github.com/Reaparr/Reaparr/commit/2e0e37e4f90405d3d7378cf4b1fc85634152d8ea))
* **WebAPI:** Propagate settings recovery failures without silent parse defaults ([d1f92de](https://github.com/Reaparr/Reaparr/commit/d1f92de4cdd5171d02c2165eccfd680e7a2a5831))
* **WebAPI:** Protect managed connection ownership and deletion ([a6c1534](https://github.com/Reaparr/Reaparr/commit/a6c1534d447da273635ce3a463d329a307a8143a))
* **WebAPI:** Queue every part of multipart TV episodes ([69c1d6e](https://github.com/Reaparr/Reaparr/commit/69c1d6e895b600b5d2e091aad37d09094879c8de))
* **WebAPI:** Reconcile confirmed empty television libraries ([3748c5d](https://github.com/Reaparr/Reaparr/commit/3748c5d151df39b8c03ea1ff6881392e51990560))
* **WebAPI:** Reconcile ready-to-move downloads during startup ([da26a18](https://github.com/Reaparr/Reaparr/commit/da26a1871635c1be1646507511cf67950307cc16))
* **WebAPI:** Recover interrupted library syncs and persist cancellation ([e41f52e](https://github.com/Reaparr/Reaparr/commit/e41f52e8a630e2b3e9bc1abe9d5e8d3e51904fe9))
* **Web-UI:** Refresh downloads once per notification ([34260ea](https://github.com/Reaparr/Reaparr/commit/34260eaf3f9138a8d40d0f8f96c67397883e5f3e))
* **WebAPI:** Refresh library totals for unchanged snapshots ([d872196](https://github.com/Reaparr/Reaparr/commit/d872196608e006903b3f4223493733b84a6197a5))
* **Web-UI:** Refresh media from successful comparison completion events ([3f7ba26](https://github.com/Reaparr/Reaparr/commit/3f7ba26f94dbc8959392e6cc8d3f71e5f8fdb1aa))
* **Web-UI:** Refresh sync queue state from authoritative snapshots ([13171e2](https://github.com/Reaparr/Reaparr/commit/13171e24198069fc00ea9526d9cc46f404eee807))
* **WebAPI:** Reject incompatible default library destinations ([c8974d7](https://github.com/Reaparr/Reaparr/commit/c8974d7fa6bb3d91bc08c86f8e13db444b744adc))
* **WebAPI:** Reject invalid saved integration and connection URLs ([cc24cdb](https://github.com/Reaparr/Reaparr/commit/cc24cdbb36b6c9f62d146bd1866dc09f6f261bce))
* **Web-UI:** Remove duplicate library sync fixture import ([ed78a3e](https://github.com/Reaparr/Reaparr/commit/ed78a3e99dca6d3036264ea2cd9dc131323b6808))
* **WebAPI:** Report known download failures as torrent errors ([d0add8a](https://github.com/Reaparr/Reaparr/commit/d0add8a1b83ff988c3865bd7feb2db19285bb22f))
* **WebAPI:** Require Sonarr setup after connection settings change ([40a9159](https://github.com/Reaparr/Reaparr/commit/40a9159a61febf2d5e35f31292c3a9a5707cb1dd))
* **Web-UI:** Require validation for current Plex credentials ([7129415](https://github.com/Reaparr/Reaparr/commit/71294153f9f9db9275d7e1f9fda98e5098f60693))
* **WebAPI:** Reserve servers while download jobs prepare ([4104cb3](https://github.com/Reaparr/Reaparr/commit/4104cb3c4c971824889c2e21ae454cae55038b77))
* **WebAPI:** Resolve local parent GUIDs when rating keys are missing ([bbe9c02](https://github.com/Reaparr/Reaparr/commit/bbe9c0282a9e1b3c7a9074f4c49686c2b8379087))
* **WebAPI:** Retain delayed retries for failed move jobs ([303265e](https://github.com/Reaparr/Reaparr/commit/303265eddf28a3a6f901aa8d00f94f5b2470870f))
* **WebAPI:** Return the recognized torrent-add failure marker ([0dbd267](https://github.com/Reaparr/Reaparr/commit/0dbd2672b8d2ae1372aee90ef1e3e2f8fa568ef1))
* **WebAPI:** Return torrent failure when uploaded media was removed ([cc5d04c](https://github.com/Reaparr/Reaparr/commit/cc5d04c2a8b76197816944e5daffc14c601741e7))
* **WebAPI:** Run Qodana with the Community .NET linter ([85ae039](https://github.com/Reaparr/Reaparr/commit/85ae039da60baaf5714cea79585f93ea1a0eca60))
* **WebAPI:** Scope download restarts to their original Plex source ([581be3b](https://github.com/Reaparr/Reaparr/commit/581be3bca29959610fc33cb789a46e5948be203b))
* **Web-UI:** Scope integration requests to their dialog owner ([db4e625](https://github.com/Reaparr/Reaparr/commit/db4e6253ebc8d1e3f90ba6c99a15313fda4c2422))
* **Web-UI:** Separate metadata and media request lifetimes ([6afbc5d](https://github.com/Reaparr/Reaparr/commit/6afbc5d67f69dd6e9403bdd5fbc5167c5c9ed6e6)), closes [#4](https://github.com/Reaparr/Reaparr/issues/4) [#698](https://github.com/Reaparr/Reaparr/issues/698)
* **Web-UI:** Separate overview totals from loaded page counts ([0f3fd59](https://github.com/Reaparr/Reaparr/commit/0f3fd59f4ac33fc43e1df12c5ddd82fce4c8e2bc))
* **WebAPI:** Share log event identity between history and live delivery ([4219c24](https://github.com/Reaparr/Reaparr/commit/4219c24234ec8d69d6abbe035b0224a0eb85e9f1))
* **Web-UI:** Show inline verification failure before retry ([87900c7](https://github.com/Reaparr/Reaparr/commit/87900c7b860f3020ff45a19dc417f412582890b6))
* **WebAPI:** Skip empty library comparison invalidation ([38f4256](https://github.com/Reaparr/Reaparr/commit/38f4256b1b84a537a7fc3cfe127fc160b15497df))
* **WebAPI:** Skip existing episode parts during task generation ([dca094f](https://github.com/Reaparr/Reaparr/commit/dca094ffa90f83ad0feb3198b8946ab5b8dabf9b))
* **WebAPI:** Specify the solution for Qodana analysis ([b524c49](https://github.com/Reaparr/Reaparr/commit/b524c49f0f36d75c74b080bb82a2ecfd9db47a30))
* **WebAPI:** Stop update checks from rebroadcasting notifications ([61747e0](https://github.com/Reaparr/Reaparr/commit/61747e00b9648736c29901564557a8d44569a85a))
* **WebAPI:** Undo newly scheduled downloads after failed switches ([77125da](https://github.com/Reaparr/Reaparr/commit/77125dae4ccfa3ff52ac4aab9b6d7f2147d05d26))
* **WebAPI:** Validate existing file sizes before completing moves ([4278e9a](https://github.com/Reaparr/Reaparr/commit/4278e9ab8e72bafd36b83352ddc510b3995ec952))
* **WebAPI:** Validate partial artifacts before resuming downloads ([5f5bbed](https://github.com/Reaparr/Reaparr/commit/5f5bbedf7697a83c36b8e179f2b43a772522bdc4))
* **WebAPI:** Validate passwords before changing usernames ([8b97561](https://github.com/Reaparr/Reaparr/commit/8b97561eea9dd997ce1173747d59bff77fd59533))
* **WebAPI:** Validate torrent source identity before creating downloads ([4861870](https://github.com/Reaparr/Reaparr/commit/48618705b230604def2f9e9a9a98914d76235899))


### Performance Improvements

* **WebAPI:** Batch duplicate movie download lookups ([919db97](https://github.com/Reaparr/Reaparr/commit/919db971d22d9d7f0ad5fb846b9f6b3259d48c97))
* **WebAPI:** Batch library refresh identity and ownership reads ([cd79866](https://github.com/Reaparr/Reaparr/commit/cd79866988fa45e4fff5f928c8a3427c98009506))
* **Web-UI:** Supersede stale library queue snapshots ([14f9957](https://github.com/Reaparr/Reaparr/commit/14f99572436902fa66f5afe8b71e45eb94f3c310)), closes [#3](https://github.com/Reaparr/Reaparr/issues/3)

# [0.41.0-dev.4](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.3...v0.41.0-dev.4) (2026-10-15)


### Bug Fixes

* **Web-UI:** Align media quality contracts and browser workflows ([818f9f9](https://github.com/Reaparr/Reaparr/commit/818f9f9aa0b426a44aa2a567a0c18af66920c783))
* **WebAPI:** Handle Plex thumbnail not found response ([6e9e447](https://github.com/Reaparr/Reaparr/commit/6e9e447eba076f78c81dc60368a0924490df5027))
* **WebAPI:** Inherit caller workflow permissions ([53c6f4c](https://github.com/Reaparr/Reaparr/commit/53c6f4c5fdde3cc2cc56b7c25e0208195c4b5e4b))
* **WebAPI:** Pin Chrome across parallel Cypress workers ([735f671](https://github.com/Reaparr/Reaparr/commit/735f671751955ad24698bc29a9558d30e7d4fc75))
* **WebAPI:** Preserve comparisons when job cancellation fails ([f53f4b6](https://github.com/Reaparr/Reaparr/commit/f53f4b672c0cd530207861011ac723d68274f69f))
* **WebAPI:** Preserve quality sorting after video quality rename ([d9bbd5e](https://github.com/Reaparr/Reaparr/commit/d9bbd5e05a47000885d46f35735dd41c755ad9b2))
* **Web-UI:** Preserve server access before library discovery ([0cfae85](https://github.com/Reaparr/Reaparr/commit/0cfae85fbc23c4c24fc9ea8be8887c686baf9c52))
* **Web-UI:** Stabilize frontend integration coverage ([70260cc](https://github.com/Reaparr/Reaparr/commit/70260cc0c721e948d38fc610782d62b6f77311dd))


### Features

* **Web-UI:** Add media comparison details and error handling ([0c02c4b](https://github.com/Reaparr/Reaparr/commit/0c02c4b963e08c77b89b4f986e1d5dc315eacdf6))
* **WebAPI:** Add support for additional download task types in processing ([dd8bbcb](https://github.com/Reaparr/Reaparr/commit/dd8bbcbcc1daae2c5265f78aaa0c4fa67da20e0b))
* **Web-UI:** Add support for music, photos, and other videos folder paths ([177cf5b](https://github.com/Reaparr/Reaparr/commit/177cf5baa8b6b6d6b8155fb5c3e7d35858e94292))
* **Web-UI:** Enhance download management with original media selection ([53cbb4d](https://github.com/Reaparr/Reaparr/commit/53cbb4d396e70113012009e826ad707a83e20a0d))
* **Web-UI:** Enhance library sync job handling and UI feedback when a Library is already syncing ([3183f55](https://github.com/Reaparr/Reaparr/commit/3183f553b68513f998080a9b7733687f4791894a))
* **Web-UI:** Enhance media confirmation settings for music and photos ([c251e3e](https://github.com/Reaparr/Reaparr/commit/c251e3ec55a3d015fae574c85459e2d8bb2fba5a))
* **WebAPI:** Enhance user settings management with additional confirmation options ([104ad08](https://github.com/Reaparr/Reaparr/commit/104ad08ce4a869f6fc41b8c56869940e64ea2a7a))
* **Web-UI:** Implement media overview for music and photos ([3a3d8d1](https://github.com/Reaparr/Reaparr/commit/3a3d8d157a93f02a185ba56a1f37500f127f74e6))
* **WebAPI:** Implement music library comparison functionality ([3c66600](https://github.com/Reaparr/Reaparr/commit/3c666006c561e5cea23c2473b348791b290728e5))
* **WebAPI:** Implement music library comparison functionality ([1f7023e](https://github.com/Reaparr/Reaparr/commit/1f7023ec9a81b25fc33ad19dd759ba6e195a2607))
* **Web-UI:** Improve account dialog accessibility and layout responsiveness ([6fd9f34](https://github.com/Reaparr/Reaparr/commit/6fd9f34ed3f57eab5f11046b7d7b46ebcfc6609d))
* **WebAPI:** The library sync totals shown and ETA are now much more accurate ([1949df7](https://github.com/Reaparr/Reaparr/commit/1949df7701472c3fc6ecb60e6c8189ae942a77b9))


### Performance Improvements

* **Web-UI:** Enhance download table rendering and state management making download updates much faster ([9ebaaa2](https://github.com/Reaparr/Reaparr/commit/9ebaaa2dd2bc58d42aaaaa2be845edc812b6646b))

# [0.41.0-dev.3](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.2...v0.41.0-dev.3) (2026-10-05)


### Bug Fixes

* **Web-UI:** Expose error translations to the lint analyzer ([1701d25](https://github.com/Reaparr/Reaparr/commit/1701d250a895c1b464afb6e6b4d725ba01c17ef5))


### Features

* **WebAPI:** Enhance error handling in Axios setup and improve alert dialog functionality ([494ce8c](https://github.com/Reaparr/Reaparr/commit/494ce8c5e56f608ca1749ca95823650328b09630))

# [0.41.0-dev.2](https://github.com/Reaparr/Reaparr/compare/v0.41.0-dev.1...v0.41.0-dev.2) (2026-10-04)


### Bug Fixes

* **WebAPI:** Preserve settings during overlapping updates ([d7139e9](https://github.com/Reaparr/Reaparr/commit/d7139e9d2b55fa4011a3157c939315b04c93f28b))
* **Web-UI:** Restore schedule after failed saves ([cc61f24](https://github.com/Reaparr/Reaparr/commit/cc61f246c6d9e3e384b7d9133432474b936f7c0c))


### Features

* **Web-UI:** Implement download limit schedule management feature ([0e5c8ed](https://github.com/Reaparr/Reaparr/commit/0e5c8ed61acb71a661519c9a4712ebdb80c908ff))
* **WebAPI:** Implement download speed limit management and scheduling ([1e89077](https://github.com/Reaparr/Reaparr/commit/1e89077488f620661eb02f420037207750b3855c))
* **Web-UI:** Introduce download schedule management functionality ([90999af](https://github.com/Reaparr/Reaparr/commit/90999af99ea08566bfedcd12781ca7c10bda1e68))

# [0.41.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.40.0...v0.41.0-dev.1) (2026-10-02)


### Bug Fixes

* **Web-UI:** Ignore negative metadata in server statistics ([0fdaaca](https://github.com/Reaparr/Reaparr/commit/0fdaaca349e602c28f3529c46280e10dfd17ba38))
* **WebAPI:** Preserve case-insensitive IMDb comparison candidates ([b36031b](https://github.com/Reaparr/Reaparr/commit/b36031b633c36c0dd988189abfc3083de7a8c02f))
* **WebAPI:** Preserve handled download job outcomes ([aa75efc](https://github.com/Reaparr/Reaparr/commit/aa75efc7d817433d6534a04fcd574a46ea897396))


### Features

* **Web-UI:** Add Server Stats views and PNG export ([986f613](https://github.com/Reaparr/Reaparr/commit/986f613abea5ba5be373c496ad80e5d1605ac575))


### Performance Improvements

* **WebAPI:** Batch TV comparisons and select one owned show ([a47b25f](https://github.com/Reaparr/Reaparr/commit/a47b25fa1dc75a89ba862786aca0d52f488aced9)), closes [#627](https://github.com/Reaparr/Reaparr/issues/627)

# [0.40.0](https://github.com/Reaparr/Reaparr/compare/v0.39.0...v0.40.0) (2026-10-01)


### Bug Fixes

* **WebAPI:** Add 404 Not Found error handling for direct download URL probes ([9cefb3f](https://github.com/Reaparr/Reaparr/commit/9cefb3f2d330acc2bfdf4673b2bf158394dd6c3c))
* **WebAPI:** Add JsonIgnore attribute to Url and Uri properties in NetworkSettingsModule.cs ([ad004fa](https://github.com/Reaparr/Reaparr/commit/ad004fab428a7994275ec3f131f8e4f4011967d9))
* **Web-UI:** Add validation messages for unique category and base URL in integration setup ([efef224](https://github.com/Reaparr/Reaparr/commit/efef22450d6f3a5a5562d7c7947684db4518759b))
* **WebAPI:** Align paging and rebuild expectations ([b2a3665](https://github.com/Reaparr/Reaparr/commit/b2a3665ea1ce016e95c994fb10e2c2154038b25d))
* **WebAPI:** Align Torznab branch ordering ([ec02f3e](https://github.com/Reaparr/Reaparr/commit/ec02f3e92f57bcbbb01a82bc1fb129e7ecbce35f))
* apply CodeRabbit auto-fixes ([9348147](https://github.com/Reaparr/Reaparr/commit/934814793c5c31672fb15efcada84e13102adc58))
* **WebAPI:** Apply configured umask to Reaparr service ([5c4c1b3](https://github.com/Reaparr/Reaparr/commit/5c4c1b3a065ef7784fcd50257f8424dd9dfdf9ae))
* **Web-UI:** Center align help row components and enhance integration dialog layout ([166809e](https://github.com/Reaparr/Reaparr/commit/166809e6292e8207e5691e5befc6a7994f7f99f2))
* **Web-UI:** Centralize refresh notification debounce ([705320b](https://github.com/Reaparr/Reaparr/commit/705320bfd99b1df57a14768bd65affcf5e588bda))
* **WebAPI:** Consolidate all-library comparison projection ([58626bd](https://github.com/Reaparr/Reaparr/commit/58626bd47a144713c7896592ce7f70c0882c441e))
* **WebAPI:** Correct integration ownership filtering ([5e857cb](https://github.com/Reaparr/Reaparr/commit/5e857cb3e757c3f5b22ccb66bf3c1344fade4d51))
* **WebAPI:** Correct total count calculation for paginated results ([#668](https://github.com/Reaparr/Reaparr/issues/668)) ([cc76dfc](https://github.com/Reaparr/Reaparr/commit/cc76dfcd49c4fb404fa8ed62652fcae7c8d8bd35))
* **WebAPI:** Correct total count calculation for paginated results ([024800a](https://github.com/Reaparr/Reaparr/commit/024800a12e14791b6d924827d103f871aedac863))
* **Web-UI:** Enable individual notification dismissal ([fc84f63](https://github.com/Reaparr/Reaparr/commit/fc84f6306aeb43a8b52ef99312ddd5749a40d36e))
* **WebAPI:** Exclude servers with paused downloads from indexer results ([#653](https://github.com/Reaparr/Reaparr/issues/653)) ([410fec0](https://github.com/Reaparr/Reaparr/commit/410fec098623e0dce06b9fe48efa475322270a32))
* **WebAPI:** Exclude servers with paused downloads from indexer results ([9b007a5](https://github.com/Reaparr/Reaparr/commit/9b007a537efd5270cc578180150f482f8d9faa5b))
* **WebAPI:** Fixed huge perf drain on the queries needed for getting indexer results ([85b8dab](https://github.com/Reaparr/Reaparr/commit/85b8dab6e77ed6c1e5c6b54f70a187d0cce11cf6))
* **Web-UI:** Fixed missing strikethrough effect on Plex servers whose access has been lost ([fa36cc4](https://github.com/Reaparr/Reaparr/commit/fa36cc47409fba8f84e2ad828e376a26321de7df))
* **WebAPI:** Fixed Radarr/Sonarr returning media results from Plex servers your dont have access to anymore ([fb9a614](https://github.com/Reaparr/Reaparr/commit/fb9a6145b72219e116593109b03dde1ed480e006))
* **WebAPI:** Fixed the integration check connection always using what is stored instead of what the user is currently trying ([236966a](https://github.com/Reaparr/Reaparr/commit/236966a73455460ba1a647ad594f85f0f8722c10))
* **WebAPI:** Format named result messages ([53b7a0a](https://github.com/Reaparr/Reaparr/commit/53b7a0af55c6904fa47412930328fe9874e7df38))
* **Web-UI:** Handle 204 responses and null data in API pipes ([4fc0a4a](https://github.com/Reaparr/Reaparr/commit/4fc0a4acfec8dc6234d3abbcbc1d2877ffd5b058))
* **WebAPI:** Handle null SEQ_ApiKey in logging configuration ([78bcebf](https://github.com/Reaparr/Reaparr/commit/78bcebf5972d84f93eab0ebf0a462dac15fe0afd))
* **WebAPI:** Handle raw background job payloads ([c1b5989](https://github.com/Reaparr/Reaparr/commit/c1b5989f68b1e97b0356657d959dec9b7c3332dc))
* **WebAPI:** Harden CI test artifacts and release workflows ([6862256](https://github.com/Reaparr/Reaparr/commit/6862256815bc5de13d169c75b864dab7121dcd60))
* **WebAPI:** Implement the generic Torznab search query type ([#652](https://github.com/Reaparr/Reaparr/issues/652)) ([44879c2](https://github.com/Reaparr/Reaparr/commit/44879c2b593f49fd548aa6c6249a05e26e9c79bd))
* **WebAPI:** Implement the generic Torznab search query type ([25ba0ab](https://github.com/Reaparr/Reaparr/commit/25ba0ab076ed0a7604aecc626de69b0482bbad46)), closes [#650](https://github.com/Reaparr/Reaparr/issues/650)
* **Web-UI:** Improve error handling for integration save and setup processes ([cd2b922](https://github.com/Reaparr/Reaparr/commit/cd2b92232d14fe09fe094114ee56fbae58a01af4))
* **WebAPI:** Order Torznab branches before paging ([ac23ce4](https://github.com/Reaparr/Reaparr/commit/ac23ce47752e9b8a8185a5f9ab625fa41fb078ec))
* **WebAPI:** Preserve custom download categories ([48a49c2](https://github.com/Reaparr/Reaparr/commit/48a49c280cf510da8af4b9d2e4f6b998cf24489e))
* **WebAPI:** Prevent unnecessary rebuilds when not dirty ([db83746](https://github.com/Reaparr/Reaparr/commit/db83746c258b51ad86d0aaf2be08efbd87de6dcf))
* **WebAPI:** Rename reserved desktop workflow token secret ([134228b](https://github.com/Reaparr/Reaparr/commit/134228bf7815a788839fce68d951afdc98ba069c))
* **WebAPI:** Report restored library access as granted ([6622bb2](https://github.com/Reaparr/Reaparr/commit/6622bb287f8bf2169921ae564ac3185b1691873c))
* **WebAPI:** Restrict reusable build workflow permissions ([eb7aa60](https://github.com/Reaparr/Reaparr/commit/eb7aa601d606d5604efde70d03d3e386afffadee))
* **WebAPI:** Return exact Torznab feed totals ([cbce658](https://github.com/Reaparr/Reaparr/commit/cbce658b082d0fa8d95de5b24ec5c65d6897c144))
* **WebAPI:** Run semantic release from repository root ([9fc0b93](https://github.com/Reaparr/Reaparr/commit/9fc0b93916e59befd95b5417e3fe149a3452a13e))
* **WebAPI:** Serialize database test setup ([e3b6560](https://github.com/Reaparr/Reaparr/commit/e3b6560b120f6adbb62b8af6082b59696419252b))
* **WebAPI:** Stabilize dispatcher sequence test ([5a97dd1](https://github.com/Reaparr/Reaparr/commit/5a97dd118e83688f81e8299c12ddc3e0b76f1d41))
* **WebAPI:** Stabilize Torznab RSS attributes ([0c73ad3](https://github.com/Reaparr/Reaparr/commit/0c73ad30c5c5f8a794f9efc81d30809f15ea22a5))
* **WebAPI:** Support Sonarr season-only searches ([#551](https://github.com/Reaparr/Reaparr/issues/551)) ([df263d4](https://github.com/Reaparr/Reaparr/commit/df263d418fe54b55f551ae6915f68795f364887b))
* **WebAPI:** Update authentication token handling in account dialog ([6075330](https://github.com/Reaparr/Reaparr/commit/607533087b5b7126f506fafc999cb521bee0f280))
* **WebAPI:** Update episode comparision loading logic to handle stale relationships ([80a0a49](https://github.com/Reaparr/Reaparr/commit/80a0a499b32b7e1fc0c0947358b6e54477686b8b))
* **WebAPI:** Update integration status after successful connection test ([2d034d4](https://github.com/Reaparr/Reaparr/commit/2d034d4137d6a4bdbfa7bec95f75265319ed6376))
* **Web-UI:** Update integration test dialog messages and UI alerts ([efc6eef](https://github.com/Reaparr/Reaparr/commit/efc6eef768d9fd1b3b649acaaacbe3425e18208f))
* **Web-UI:** Update validation messages for integration setup ([6d0ebf9](https://github.com/Reaparr/Reaparr/commit/6d0ebf903b79285cf7f3a3a5afc5b7b3a856fd2c))
* **WebAPI:** Use enabled SSL option in Downloadclient when setting up Radarr/Sonarr configuration ([71ee4b0](https://github.com/Reaparr/Reaparr/commit/71ee4b0f10e110a239267058dce2e65ac735aae5))
* **WebAPI:** Use published Cypress action tag ([cd8862e](https://github.com/Reaparr/Reaparr/commit/cd8862e9e4cb18f23607569d37a8c44c940dba13))


### Features

* **WebAPI:** Add auto migration for Sonarr/Radarr new api key system ([02d46ca](https://github.com/Reaparr/Reaparr/commit/02d46cab30bcbdf62b23e6361668a3174cb266f1))
* **Web-UI:** Add connection status indicators for integrations cards ([b1bd4c2](https://github.com/Reaparr/Reaparr/commit/b1bd4c21011ecddceed62455cf1600e8abc9cfa5))
* **WebAPI:** Add connection test functionality for Radarr and Sonarr integrations on Reaparr start-up ([1ae10ab](https://github.com/Reaparr/Reaparr/commit/1ae10abb9f97e37aa58d2af2e1ced38e1668a77b))
* **Web-UI:** Add delete integration confirmation dialog ([5fc05f6](https://github.com/Reaparr/Reaparr/commit/5fc05f62d9a9ab6c4d6a23516aac1384e277ba95))
* **Web-UI:** Add media load error handling and retry functionality ([598ebe0](https://github.com/Reaparr/Reaparr/commit/598ebe0e85048bf78e1635cfc7360e21d9fab605))
* **WebAPI:** Add multi-integration support for Radarr and Sonarr ([4663459](https://github.com/Reaparr/Reaparr/commit/466345962b1ba724129b2f3d0932dfa41c5b4ff1))
* **Web-UI:** Add save and setup button to integration dialogs ([dd1aaa9](https://github.com/Reaparr/Reaparr/commit/dd1aaa901219d3ad351e3610268ed0d484346ed3))
* **WebAPI:** Add SEQ_ApiKey support for Seq logging configuration ([67b912e](https://github.com/Reaparr/Reaparr/commit/67b912e44fd046bee47192f9e120116566268e98))
* **Web-UI:** Add validation step to integration setup process ([c66f860](https://github.com/Reaparr/Reaparr/commit/c66f860480dd1a0fe4d6f77bad2b490a30b72018))
* **Web-UI:** Enhance folder path management with new tab UI elements and allow adding custom download paths ([4c18be7](https://github.com/Reaparr/Reaparr/commit/4c18be78e761e41d1af094064af2156b9280543b))
* **Web-UI:** Enhance mobile responsiveness for media components ([011fcb1](https://github.com/Reaparr/Reaparr/commit/011fcb1d6946203e485d0bd7a61c1cf3178c105f))
* **WebAPI:** Implement genre type recalculation command and handler on startup ([b1223c8](https://github.com/Reaparr/Reaparr/commit/b1223c8167c414488e566404b658c0cc42523246))
* **Web-UI:** Implement integration management UI with overview and setup dialogs ([1f72f65](https://github.com/Reaparr/Reaparr/commit/1f72f65192c1b9c7844903b66d3f2311cf725bab))
* **WebAPI:** Implement integration setup progress tracking for Radarr and Sonarr ([c3cc659](https://github.com/Reaparr/Reaparr/commit/c3cc659bf5e11b6ff61b347af2f19566dff378a4))
* **Web-UI:** Improve accessibility with localized aria-labels ([7dbda94](https://github.com/Reaparr/Reaparr/commit/7dbda94aaf6083591a8c332d8eac2b2e4c8f72f4))
* **WebAPI:** Introduce PlexGenreType enum and extensions for genre mapping ([afdc67e](https://github.com/Reaparr/Reaparr/commit/afdc67ef11106dd28d91e90ea4c98388cf142e6b))
* **Web-UI:** Make Reaparr UI responsive on mobile viewports ([4642dc1](https://github.com/Reaparr/Reaparr/commit/4642dc130028c72a6e7b62f6539ce1494564b48d))


### Performance Improvements

* **WebAPI:** Add composite indexes for improved query performance ([2d95a0b](https://github.com/Reaparr/Reaparr/commit/2d95a0be81c99beaeb0ee77157f1f4b04011e18a))
* **WebAPI:** Discover backend tests dynamically ([c516282](https://github.com/Reaparr/Reaparr/commit/c5162822b17d50728c4c9e5b0109e888228c065d))
* **WebAPI:** Enhance comparison logic for TV shows, seasons, and episodes ([4f5d467](https://github.com/Reaparr/Reaparr/commit/4f5d4671111f1f5f64b09d976eb8ec566afb2f0d))
* **WebAPI:** Enhance indexing for search optimization in movie and TV show configurations ([e9ab255](https://github.com/Reaparr/Reaparr/commit/e9ab255f03edd2699d59cc5daed8b7d90d2cc528))
* **WebAPI:** Optimize media overview commands for movies and TV shows ([f2ab88b](https://github.com/Reaparr/Reaparr/commit/f2ab88ba6c8f859cbd778f788168ff28322640e3))
* **WebAPI:** Update project references and improve database setup handling during testing ([f223944](https://github.com/Reaparr/Reaparr/commit/f2239449469bae8e0677e5ef99bd4d5cd8a6359e))

# [0.40.0-dev.4](https://github.com/Reaparr/Reaparr/compare/v0.40.0-dev.3...v0.40.0-dev.4) (2026-09-21)


### Bug Fixes

* **WebAPI:** Add 404 Not Found error handling for direct download URL probes ([9cefb3f](https://github.com/Reaparr/Reaparr/commit/9cefb3f2d330acc2bfdf4673b2bf158394dd6c3c))
* **WebAPI:** Consolidate all-library comparison projection ([58626bd](https://github.com/Reaparr/Reaparr/commit/58626bd47a144713c7896592ce7f70c0882c441e))
* **WebAPI:** Update episode comparision loading logic to handle stale relationships ([80a0a49](https://github.com/Reaparr/Reaparr/commit/80a0a499b32b7e1fc0c0947358b6e54477686b8b))


### Features

* **Web-UI:** Enhance mobile responsiveness for media components ([011fcb1](https://github.com/Reaparr/Reaparr/commit/011fcb1d6946203e485d0bd7a61c1cf3178c105f))
* **Web-UI:** Improve accessibility with localized aria-labels ([7dbda94](https://github.com/Reaparr/Reaparr/commit/7dbda94aaf6083591a8c332d8eac2b2e4c8f72f4))
* **Web-UI:** Make Reaparr UI responsive on mobile viewports ([4642dc1](https://github.com/Reaparr/Reaparr/commit/4642dc130028c72a6e7b62f6539ce1494564b48d))

# [0.40.0-dev.3](https://github.com/Reaparr/Reaparr/compare/v0.40.0-dev.2...v0.40.0-dev.3) (2026-09-17)


### Bug Fixes

* **WebAPI:** Add JsonIgnore attribute to Url and Uri properties in NetworkSettingsModule.cs ([ad004fa](https://github.com/Reaparr/Reaparr/commit/ad004fab428a7994275ec3f131f8e4f4011967d9))
* **WebAPI:** Correct total count calculation for paginated results ([#668](https://github.com/Reaparr/Reaparr/issues/668)) ([cc76dfc](https://github.com/Reaparr/Reaparr/commit/cc76dfcd49c4fb404fa8ed62652fcae7c8d8bd35))
* **WebAPI:** Correct total count calculation for paginated results ([024800a](https://github.com/Reaparr/Reaparr/commit/024800a12e14791b6d924827d103f871aedac863))
* **WebAPI:** Fixed huge perf drain on the queries needed for getting indexer results ([85b8dab](https://github.com/Reaparr/Reaparr/commit/85b8dab6e77ed6c1e5c6b54f70a187d0cce11cf6))
* **WebAPI:** Handle null SEQ_ApiKey in logging configuration ([78bcebf](https://github.com/Reaparr/Reaparr/commit/78bcebf5972d84f93eab0ebf0a462dac15fe0afd))
* **WebAPI:** Return exact Torznab feed totals ([cbce658](https://github.com/Reaparr/Reaparr/commit/cbce658b082d0fa8d95de5b24ec5c65d6897c144))
* **WebAPI:** Stabilize Torznab RSS attributes ([0c73ad3](https://github.com/Reaparr/Reaparr/commit/0c73ad30c5c5f8a794f9efc81d30809f15ea22a5))


### Features

* **WebAPI:** Add SEQ_ApiKey support for Seq logging configuration ([67b912e](https://github.com/Reaparr/Reaparr/commit/67b912e44fd046bee47192f9e120116566268e98))


### Performance Improvements

* **WebAPI:** Add composite indexes for improved query performance ([2d95a0b](https://github.com/Reaparr/Reaparr/commit/2d95a0be81c99beaeb0ee77157f1f4b04011e18a))
* **WebAPI:** Enhance indexing for search optimization in movie and TV show configurations ([e9ab255](https://github.com/Reaparr/Reaparr/commit/e9ab255f03edd2699d59cc5daed8b7d90d2cc528))

# [0.40.0-dev.2](https://github.com/Reaparr/Reaparr/compare/v0.40.0-dev.1...v0.40.0-dev.2) (2026-09-14)


### Bug Fixes

* **WebAPI:** Align paging and rebuild expectations ([b2a3665](https://github.com/Reaparr/Reaparr/commit/b2a3665ea1ce016e95c994fb10e2c2154038b25d))
* **WebAPI:** Align Torznab branch ordering ([ec02f3e](https://github.com/Reaparr/Reaparr/commit/ec02f3e92f57bcbbb01a82bc1fb129e7ecbce35f))
* apply CodeRabbit auto-fixes ([9348147](https://github.com/Reaparr/Reaparr/commit/934814793c5c31672fb15efcada84e13102adc58))
* **WebAPI:** Apply configured umask to Reaparr service ([5c4c1b3](https://github.com/Reaparr/Reaparr/commit/5c4c1b3a065ef7784fcd50257f8424dd9dfdf9ae))
* **Web-UI:** Centralize refresh notification debounce ([705320b](https://github.com/Reaparr/Reaparr/commit/705320bfd99b1df57a14768bd65affcf5e588bda))
* **WebAPI:** Order Torznab branches before paging ([ac23ce4](https://github.com/Reaparr/Reaparr/commit/ac23ce47752e9b8a8185a5f9ab625fa41fb078ec))
* **WebAPI:** Prevent unnecessary rebuilds when not dirty ([db83746](https://github.com/Reaparr/Reaparr/commit/db83746c258b51ad86d0aaf2be08efbd87de6dcf))
* **WebAPI:** Report restored library access as granted ([6622bb2](https://github.com/Reaparr/Reaparr/commit/6622bb287f8bf2169921ae564ac3185b1691873c))
* **WebAPI:** Stabilize dispatcher sequence test ([5a97dd1](https://github.com/Reaparr/Reaparr/commit/5a97dd118e83688f81e8299c12ddc3e0b76f1d41))
* **WebAPI:** Update authentication token handling in account dialog ([6075330](https://github.com/Reaparr/Reaparr/commit/607533087b5b7126f506fafc999cb521bee0f280))


### Features

* **Web-UI:** Add media load error handling and retry functionality ([598ebe0](https://github.com/Reaparr/Reaparr/commit/598ebe0e85048bf78e1635cfc7360e21d9fab605))
* **WebAPI:** Implement genre type recalculation command and handler on startup ([b1223c8](https://github.com/Reaparr/Reaparr/commit/b1223c8167c414488e566404b658c0cc42523246))
* **WebAPI:** Introduce PlexGenreType enum and extensions for genre mapping ([afdc67e](https://github.com/Reaparr/Reaparr/commit/afdc67ef11106dd28d91e90ea4c98388cf142e6b))


### Performance Improvements

* **WebAPI:** Optimize media overview commands for movies and TV shows ([f2ab88b](https://github.com/Reaparr/Reaparr/commit/f2ab88ba6c8f859cbd778f788168ff28322640e3))

# [0.40.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.39.0...v0.40.0-dev.1) (2026-09-11)


### Bug Fixes

* **Web-UI:** Add validation messages for unique category and base URL in integration setup ([efef224](https://github.com/Reaparr/Reaparr/commit/efef22450d6f3a5a5562d7c7947684db4518759b))
* **Web-UI:** Center align help row components and enhance integration dialog layout ([166809e](https://github.com/Reaparr/Reaparr/commit/166809e6292e8207e5691e5befc6a7994f7f99f2))
* **WebAPI:** Correct integration ownership filtering ([5e857cb](https://github.com/Reaparr/Reaparr/commit/5e857cb3e757c3f5b22ccb66bf3c1344fade4d51))
* **Web-UI:** Enable individual notification dismissal ([fc84f63](https://github.com/Reaparr/Reaparr/commit/fc84f6306aeb43a8b52ef99312ddd5749a40d36e))
* **WebAPI:** Exclude servers with paused downloads from indexer results ([#653](https://github.com/Reaparr/Reaparr/issues/653)) ([410fec0](https://github.com/Reaparr/Reaparr/commit/410fec098623e0dce06b9fe48efa475322270a32))
* **WebAPI:** Exclude servers with paused downloads from indexer results ([9b007a5](https://github.com/Reaparr/Reaparr/commit/9b007a537efd5270cc578180150f482f8d9faa5b))
* **Web-UI:** Fixed missing strikethrough effect on Plex servers whose access has been lost ([fa36cc4](https://github.com/Reaparr/Reaparr/commit/fa36cc47409fba8f84e2ad828e376a26321de7df))
* **WebAPI:** Fixed Radarr/Sonarr returning media results from Plex servers your dont have access to anymore ([fb9a614](https://github.com/Reaparr/Reaparr/commit/fb9a6145b72219e116593109b03dde1ed480e006))
* **WebAPI:** Fixed the integration check connection always using what is stored instead of what the user is currently trying ([236966a](https://github.com/Reaparr/Reaparr/commit/236966a73455460ba1a647ad594f85f0f8722c10))
* **WebAPI:** Format named result messages ([53b7a0a](https://github.com/Reaparr/Reaparr/commit/53b7a0af55c6904fa47412930328fe9874e7df38))
* **Web-UI:** Handle 204 responses and null data in API pipes ([4fc0a4a](https://github.com/Reaparr/Reaparr/commit/4fc0a4acfec8dc6234d3abbcbc1d2877ffd5b058))
* **WebAPI:** Handle raw background job payloads ([c1b5989](https://github.com/Reaparr/Reaparr/commit/c1b5989f68b1e97b0356657d959dec9b7c3332dc))
* **WebAPI:** Harden CI test artifacts and release workflows ([6862256](https://github.com/Reaparr/Reaparr/commit/6862256815bc5de13d169c75b864dab7121dcd60))
* **WebAPI:** Implement the generic Torznab search query type ([#652](https://github.com/Reaparr/Reaparr/issues/652)) ([44879c2](https://github.com/Reaparr/Reaparr/commit/44879c2b593f49fd548aa6c6249a05e26e9c79bd))
* **WebAPI:** Implement the generic Torznab search query type ([25ba0ab](https://github.com/Reaparr/Reaparr/commit/25ba0ab076ed0a7604aecc626de69b0482bbad46)), closes [#650](https://github.com/Reaparr/Reaparr/issues/650)
* **Web-UI:** Improve error handling for integration save and setup processes ([cd2b922](https://github.com/Reaparr/Reaparr/commit/cd2b92232d14fe09fe094114ee56fbae58a01af4))
* **WebAPI:** Preserve custom download categories ([48a49c2](https://github.com/Reaparr/Reaparr/commit/48a49c280cf510da8af4b9d2e4f6b998cf24489e))
* **WebAPI:** Rename reserved desktop workflow token secret ([134228b](https://github.com/Reaparr/Reaparr/commit/134228bf7815a788839fce68d951afdc98ba069c))
* **WebAPI:** Restrict reusable build workflow permissions ([eb7aa60](https://github.com/Reaparr/Reaparr/commit/eb7aa601d606d5604efde70d03d3e386afffadee))
* **WebAPI:** Run semantic release from repository root ([9fc0b93](https://github.com/Reaparr/Reaparr/commit/9fc0b93916e59befd95b5417e3fe149a3452a13e))
* **WebAPI:** Serialize database test setup ([e3b6560](https://github.com/Reaparr/Reaparr/commit/e3b6560b120f6adbb62b8af6082b59696419252b))
* **WebAPI:** Support Sonarr season-only searches ([#551](https://github.com/Reaparr/Reaparr/issues/551)) ([df263d4](https://github.com/Reaparr/Reaparr/commit/df263d418fe54b55f551ae6915f68795f364887b))
* **WebAPI:** Update integration status after successful connection test ([2d034d4](https://github.com/Reaparr/Reaparr/commit/2d034d4137d6a4bdbfa7bec95f75265319ed6376))
* **Web-UI:** Update integration test dialog messages and UI alerts ([efc6eef](https://github.com/Reaparr/Reaparr/commit/efc6eef768d9fd1b3b649acaaacbe3425e18208f))
* **Web-UI:** Update validation messages for integration setup ([6d0ebf9](https://github.com/Reaparr/Reaparr/commit/6d0ebf903b79285cf7f3a3a5afc5b7b3a856fd2c))
* **WebAPI:** Use enabled SSL option in Downloadclient when setting up Radarr/Sonarr configuration ([71ee4b0](https://github.com/Reaparr/Reaparr/commit/71ee4b0f10e110a239267058dce2e65ac735aae5))
* **WebAPI:** Use published Cypress action tag ([cd8862e](https://github.com/Reaparr/Reaparr/commit/cd8862e9e4cb18f23607569d37a8c44c940dba13))


### Features

* **WebAPI:** Add auto migration for Sonarr/Radarr new api key system ([02d46ca](https://github.com/Reaparr/Reaparr/commit/02d46cab30bcbdf62b23e6361668a3174cb266f1))
* **Web-UI:** Add connection status indicators for integrations cards ([b1bd4c2](https://github.com/Reaparr/Reaparr/commit/b1bd4c21011ecddceed62455cf1600e8abc9cfa5))
* **WebAPI:** Add connection test functionality for Radarr and Sonarr integrations on Reaparr start-up ([1ae10ab](https://github.com/Reaparr/Reaparr/commit/1ae10abb9f97e37aa58d2af2e1ced38e1668a77b))
* **Web-UI:** Add delete integration confirmation dialog ([5fc05f6](https://github.com/Reaparr/Reaparr/commit/5fc05f62d9a9ab6c4d6a23516aac1384e277ba95))
* **WebAPI:** Add multi-integration support for Radarr and Sonarr ([4663459](https://github.com/Reaparr/Reaparr/commit/466345962b1ba724129b2f3d0932dfa41c5b4ff1))
* **Web-UI:** Add save and setup button to integration dialogs ([dd1aaa9](https://github.com/Reaparr/Reaparr/commit/dd1aaa901219d3ad351e3610268ed0d484346ed3))
* **Web-UI:** Add validation step to integration setup process ([c66f860](https://github.com/Reaparr/Reaparr/commit/c66f860480dd1a0fe4d6f77bad2b490a30b72018))
* **Web-UI:** Enhance folder path management with new tab UI elements and allow adding custom download paths ([4c18be7](https://github.com/Reaparr/Reaparr/commit/4c18be78e761e41d1af094064af2156b9280543b))
* **Web-UI:** Implement integration management UI with overview and setup dialogs ([1f72f65](https://github.com/Reaparr/Reaparr/commit/1f72f65192c1b9c7844903b66d3f2311cf725bab))
* **WebAPI:** Implement integration setup progress tracking for Radarr and Sonarr ([c3cc659](https://github.com/Reaparr/Reaparr/commit/c3cc659bf5e11b6ff61b347af2f19566dff378a4))


### Performance Improvements

* **WebAPI:** Discover backend tests dynamically ([c516282](https://github.com/Reaparr/Reaparr/commit/c5162822b17d50728c4c9e5b0109e888228c065d))
* **WebAPI:** Enhance comparison logic for TV shows, seasons, and episodes ([4f5d467](https://github.com/Reaparr/Reaparr/commit/4f5d4671111f1f5f64b09d976eb8ec566afb2f0d))
* **WebAPI:** Update project references and improve database setup handling during testing ([f223944](https://github.com/Reaparr/Reaparr/commit/f2239449469bae8e0677e5ef99bd4d5cd8a6359e))

# [0.40.0-dev.2](https://github.com/Reaparr/Reaparr/compare/v0.40.0-dev.1...v0.40.0-dev.2) (2026-09-08)


### Bug Fixes

* **WebAPI:** Implement the generic Torznab search query type ([#652](https://github.com/Reaparr/Reaparr/issues/652)) ([44879c2](https://github.com/Reaparr/Reaparr/commit/44879c2b593f49fd548aa6c6249a05e26e9c79bd))
* **WebAPI:** Implement the generic Torznab search query type ([25ba0ab](https://github.com/Reaparr/Reaparr/commit/25ba0ab076ed0a7604aecc626de69b0482bbad46)), closes [#650](https://github.com/Reaparr/Reaparr/issues/650)

# [0.40.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.39.0...v0.40.0-dev.1) (2026-09-08)


### Bug Fixes

* **WebAPI:** Exclude servers with paused downloads from indexer results ([#653](https://github.com/Reaparr/Reaparr/issues/653)) ([410fec0](https://github.com/Reaparr/Reaparr/commit/410fec098623e0dce06b9fe48efa475322270a32))
* **WebAPI:** Exclude servers with paused downloads from indexer results ([9b007a5](https://github.com/Reaparr/Reaparr/commit/9b007a537efd5270cc578180150f482f8d9faa5b))
* **Web-UI:** Fixed missing strikethrough effect on Plex servers whose access has been lost ([fa36cc4](https://github.com/Reaparr/Reaparr/commit/fa36cc47409fba8f84e2ad828e376a26321de7df))


### Features

* **WebAPI:** Add auto migration for Sonarr/Radarr new api key system ([02d46ca](https://github.com/Reaparr/Reaparr/commit/02d46cab30bcbdf62b23e6361668a3174cb266f1))
* **Web-UI:** Add connection status indicators for integrations cards ([b1bd4c2](https://github.com/Reaparr/Reaparr/commit/b1bd4c21011ecddceed62455cf1600e8abc9cfa5))
* **WebAPI:** Add connection test functionality for Radarr and Sonarr integrations on Reaparr start-up ([1ae10ab](https://github.com/Reaparr/Reaparr/commit/1ae10abb9f97e37aa58d2af2e1ced38e1668a77b))
* **Web-UI:** Add delete integration confirmation dialog ([5fc05f6](https://github.com/Reaparr/Reaparr/commit/5fc05f62d9a9ab6c4d6a23516aac1384e277ba95))
* **WebAPI:** Add multi-integration support for Radarr and Sonarr ([4663459](https://github.com/Reaparr/Reaparr/commit/466345962b1ba724129b2f3d0932dfa41c5b4ff1))
* **Web-UI:** Add validation step to integration setup process ([c66f860](https://github.com/Reaparr/Reaparr/commit/c66f860480dd1a0fe4d6f77bad2b490a30b72018))
* **Web-UI:** Enhance folder path management with new tab UI elements and allow adding custom download paths ([4c18be7](https://github.com/Reaparr/Reaparr/commit/4c18be78e761e41d1af094064af2156b9280543b))
* **Web-UI:** Implement integration management UI with overview and setup dialogs ([1f72f65](https://github.com/Reaparr/Reaparr/commit/1f72f65192c1b9c7844903b66d3f2311cf725bab))
* **WebAPI:** Implement integration setup progress tracking for Radarr and Sonarr ([c3cc659](https://github.com/Reaparr/Reaparr/commit/c3cc659bf5e11b6ff61b347af2f19566dff378a4))


### Performance Improvements

* **WebAPI:** Enhance comparison logic for TV shows, seasons, and episodes ([4f5d467](https://github.com/Reaparr/Reaparr/commit/4f5d4671111f1f5f64b09d976eb8ec566afb2f0d))

# [0.39.0](https://github.com/Reaparr/Reaparr/compare/v0.38.3...v0.39.0) (2026-08-26)


### Bug Fixes

* **WebAPI:** Add UMASK environment variable for group-writable files ([6d43c92](https://github.com/Reaparr/Reaparr/commit/6d43c9246fd5c1e09c4d5581f16675592001b996))
* **Web-UI:** Adjust column widths in downloads table ([41c1a9d](https://github.com/Reaparr/Reaparr/commit/41c1a9d405b09fee8d73b9aeac2faf27c33b288c))
* **WebAPI:** Align ToParentState Missing/Partial semantics and test matching ([795a281](https://github.com/Reaparr/Reaparr/commit/795a2810ab56ab8ea5af946eec4e57f23f278e8c))
* apply CodeRabbit auto-fixes ([3bf6754](https://github.com/Reaparr/Reaparr/commit/3bf67549430e52c7f0d81dbefff2290013589457))
* **WebAPI:** Auto cancel a Plex Library when the access token is invalidated mid-run ([c418332](https://github.com/Reaparr/Reaparr/commit/c4183329ac9bbbbe086bf89cb636e73b371f6450))
* **WebAPI:** avoid duplicate queued jobs ([948794f](https://github.com/Reaparr/Reaparr/commit/948794f27dfe05f2e8c9fec6ae4becf44b132dc3))
* **Web-UI:** Correct store import usage ([f1bc11e](https://github.com/Reaparr/Reaparr/commit/f1bc11edd99170258e30d8a2d1dc950b03067f73))
* **WebAPI:** Correct TV comparison state filtering ([a9e547d](https://github.com/Reaparr/Reaparr/commit/a9e547dfeef2eea3ccdbf2ea39da59f1062df070))
* **WebAPI:** Deduplicate Plex library refresh rows ([d38720d](https://github.com/Reaparr/Reaparr/commit/d38720d6c6d058be070afc0fb9a08dd7f22b8f28))
* **Web-UI:** Disable cancel button when deleting a server ([9a027e3](https://github.com/Reaparr/Reaparr/commit/9a027e30e80d27cc0a7c95e35386318cfdc53f4b))
* **Web-UI:** Display ETA in library media sync dialog ([0f0e163](https://github.com/Reaparr/Reaparr/commit/0f0e16356eacd744519b7055ff405cfb8cd76d84))
* **WebAPI:** Downloading from a server which has not auth token anymo… ([#649](https://github.com/Reaparr/Reaparr/issues/649)) ([5b7becd](https://github.com/Reaparr/Reaparr/commit/5b7becdf25a5058366d6737ff24a3b53db6ba501))
* **WebAPI:** Downloading from a server which has not auth token anymore will now correctly make as AuthError ([6519804](https://github.com/Reaparr/Reaparr/commit/6519804a9c7651281aeb7d6be8abfadac60cc500))
* **Web-UI:** Enhance download notification translations for TV shows, seasons, and episodes ([3deb5a7](https://github.com/Reaparr/Reaparr/commit/3deb5a788d0db93fc42453e1a23d28b45f669fc9))
* **WebAPI:** Enhance download task retry logic and status handling ([981c712](https://github.com/Reaparr/Reaparr/commit/981c712ea2759866a3643bdf46922b94f2344695))
* **WebAPI:** Enhance media query cache initialization before background jobs ([d6bd17a](https://github.com/Reaparr/Reaparr/commit/d6bd17af40f5883eb290611fca6f7beddcf443a2))
* **WebAPI:** Exclude disabled libraries from comparison queueing in SetServerOwned ([9b492c7](https://github.com/Reaparr/Reaparr/commit/9b492c70779aa5e692dbe672608e378a3b3260a4))
* **WebAPI:** Fix concurrency group to prevent reusable workflow job cancellation ([9b12d93](https://github.com/Reaparr/Reaparr/commit/9b12d934de5bea62523791b10ef08bf197ae688e))
* **WebAPI:** Fix exception: resume only when the Direct Download snapshot contains at least one chunk ([051cd2f](https://github.com/Reaparr/Reaparr/commit/051cd2f014c05e4788d78f9ee793b00dc8d3c537))
* **Web-UI:** Fix poster hover overlay for items with missing thumbnails ([cce751b](https://github.com/Reaparr/Reaparr/commit/cce751badc02995d470d4518cc04e16ba12befa1))
* **WebAPI:** Fix stopping scheduler first ([bfab6d0](https://github.com/Reaparr/Reaparr/commit/bfab6d01e9a18acf24a80a8bead44322f2474c29))
* **Web-UI:** Fix the download confirmation destination menu not working when there are no custom paths ([6233562](https://github.com/Reaparr/Reaparr/commit/62335624099ade7df12a22d31c339f33c3ff3fe1))
* **Web-UI:** Fix the flashing of not synced media in media overview while it was still loading ([ab0bbca](https://github.com/Reaparr/Reaparr/commit/ab0bbcaef933fe0955d5667a15b27418fa5090f7))
* **WebAPI:** Fix the missing ETA when downloaded files are moved ([49d432f](https://github.com/Reaparr/Reaparr/commit/49d432f76b9b9ae1bd8199a65c3f1958a4065ceb))
* **WebAPI:** Fixed an exceptions when a disabled Plex library is re-synced ([13c08ad](https://github.com/Reaparr/Reaparr/commit/13c08ad22b43a4d7ea6215f523c6a3d03fa7b0d5))
* **WebAPI:** Fixed an Plex server returning an unauthorized response when loading thumbnails ([0974078](https://github.com/Reaparr/Reaparr/commit/09740789bb7c12287e87207cad5e6cd5621bc34c))
* **WebAPI:** Fixed incorrect default Plex library destination assinged to Music and Photo's libraries ([432b3aa](https://github.com/Reaparr/Reaparr/commit/432b3aaabad5eb215296db3d81826e7fb48ff693))
* **Web-UI:** Fixed missing progress when the CheckAllConnectionsStatusByPlexServerJob runs in the dialog ([fc79563](https://github.com/Reaparr/Reaparr/commit/fc7956331d8b127fcf6974a47e2b16df20134d57))
* **Web-UI:** Fixed the clear completion dialog clearing the wrong Download table of completed download tasks ([c198a5c](https://github.com/Reaparr/Reaparr/commit/c198a5c33bbd356ab679c17c7db4b2cc8f195018))
* **Web-UI:** Fixed the issue where all Plex servers were shown when re-syncing the Plex Libraries from the Plex Server settings ([cba0f76](https://github.com/Reaparr/Reaparr/commit/cba0f76b61ea6d63b3a9e091b88cf86ccb43a7bf))
* **Web-UI:** Fixed the media overview not returning to the last scroll position ([793bb4a](https://github.com/Reaparr/Reaparr/commit/793bb4ad6c48b533af7dcf90a269b9bcf68b82da))
* **WebAPI:** Fixed the missing quality options in the media filter ([89aed96](https://github.com/Reaparr/Reaparr/commit/89aed9616dafb55b530ddc94718d4d821b4d0f9f))
* **Web-UI:** Fixed the overflow of long titles which now dynamicy sizes the title based on its length in media posters ([10370b2](https://github.com/Reaparr/Reaparr/commit/10370b2d4e228ca506ed1aa31a025679083673ed))
* **Web-UI:** Fixed the Plex account refresh menu showing all accounts as loading when only 1 account has been requested to be refreshed ([56e008d](https://github.com/Reaparr/Reaparr/commit/56e008d2a1b40408fd23bf14c001a08f9b9dd969))
* **WebAPI:** Fixed tv-show/season download task not showing the total ETA ([2dc326a](https://github.com/Reaparr/Reaparr/commit/2dc326a52f4febb310fd30a8d9082218d5fb02ea))
* **WebAPI:** Flatten comparison detail episodes ([4440133](https://github.com/Reaparr/Reaparr/commit/444013385cb934dff11b23b09c8779c4c78d0956))
* **WebAPI:** Handle empty thumbnail responses ([5fb8557](https://github.com/Reaparr/Reaparr/commit/5fb85577426fa79e13c8d1978f5cdcbca85de6d4))
* **WebAPI:** Handle LibrarySync job cancellation when state changes during deletion ([ad54f0d](https://github.com/Reaparr/Reaparr/commit/ad54f0d0e4005a70f18d64b0906f3651022f9dd6))
* **WebAPI:** Improve cancellation handling in download tasks ([d1c2be9](https://github.com/Reaparr/Reaparr/commit/d1c2be971bb2110d7ae8025421c898b5a4d239da))
* **WebAPI:** Increase database retry interval for Quartz jobs ([226485c](https://github.com/Reaparr/Reaparr/commit/226485c50bca40aba7a75b14120f649350a1e44c))
* **background-jobs:** isolate TickerQ execution context ([28c0fc8](https://github.com/Reaparr/Reaparr/commit/28c0fc8ac2e0be0debc8e2a85bed5c09fdb0e88b))
* **WebAPI:** Mark library sync as completed before continiung with comparision job ([c8d794c](https://github.com/Reaparr/Reaparr/commit/c8d794cf5f205f19b86368fc985e1ebddf4b3dce))
* **Web-UI:** Normalize scrollbar styling ([d03a2af](https://github.com/Reaparr/Reaparr/commit/d03a2afa8f0ec11e5de4ce99c9572dbd4e740bb1))
* **Web-UI:** Only show relevant library sync jobs in the SyncServerMediaDialog.vue when opened ([4222ed1](https://github.com/Reaparr/Reaparr/commit/4222ed1eb28fcb6bcdb6e5fca67e08fc7a035437))
* **WebAPI:** Only use Plex accounts that are still valid ([e297942](https://github.com/Reaparr/Reaparr/commit/e297942cd02d52662ea68b38f12bbadc91edd353))
* **WebAPI:** Optimize Plex server deletion logic ([f501fb4](https://github.com/Reaparr/Reaparr/commit/f501fb47e1d0bcf54bd455baeda6e2b742cc42c9))
* **WebAPI:** persist Plex token validation state ([e00bfce](https://github.com/Reaparr/Reaparr/commit/e00bfce566b812b869afeab256da4738d226ed54))
* preserve reparented TV hierarchy during sync ([b949f3c](https://github.com/Reaparr/Reaparr/commit/b949f3cca2e20233cb79cc9348ce2548630e3e48))
* **WebAPI:** Prevent duplicate library comparison job triggers ([588a1bc](https://github.com/Reaparr/Reaparr/commit/588a1bc0d1fe28615b474428f7957f3f2f188c62))
* **WebAPI:** Prevent duplicate library sync execution ([d152b8c](https://github.com/Reaparr/Reaparr/commit/d152b8c37d4876ec991b3233806d86091d7cb218))
* **Web-UI:** Prevent empty media flash during filter refresh ([721a761](https://github.com/Reaparr/Reaparr/commit/721a7614ba0efff87ce27b63e770379c7365baeb))
* **WebAPI:** Project TV show detail comparison state ([3320857](https://github.com/Reaparr/Reaparr/commit/3320857afa3f0dcbb27c2cea48800565dbae1a09))
* **WebAPI:** queue sync for changed plex libraries ([1b89ea0](https://github.com/Reaparr/Reaparr/commit/1b89ea097f2b45cecfa40c43558eff5c19cd90cf))
* **WebAPI:** Re-implement retry logic for download tasks especially when the connection is poor ([646b805](https://github.com/Reaparr/Reaparr/commit/646b805433607545f52832b3c4b885861b845b05))
* **WebAPI:** Recompute TV library sync metrics ([ce50624](https://github.com/Reaparr/Reaparr/commit/ce50624814314377942e43414b31dc1542343d54))
* **WebAPI:** Remove concurrency block to fix reusable workflow job cancellation ([9d27992](https://github.com/Reaparr/Reaparr/commit/9d279922f9dcc122182ab1f1f6fd90d0667a08c5))
* **WebAPI:** Remove library access for revoked servers ([94308a6](https://github.com/Reaparr/Reaparr/commit/94308a67475a81673d671f79a3128398026bcdca))
* **Web-UI:** Requeue enabled unsynced libraries ([36d7da1](https://github.com/Reaparr/Reaparr/commit/36d7da14c2ac443a15afa2f38cbfcf8de80bb926))
* **WebAPI:** Requeue enabled unsynced libraries ([c213405](https://github.com/Reaparr/Reaparr/commit/c21340572b113a24daaad26c4148e431b3ebde20))
* **WebAPI:** Require requests for queued background jobs ([ae0d9e3](https://github.com/Reaparr/Reaparr/commit/ae0d9e3757ecd1ed0a179e92dfa9d01524af76df))
* **Web-UI:** Reset media navigation indexes on query change ([ed0f5c5](https://github.com/Reaparr/Reaparr/commit/ed0f5c5eec8a01b29dd0843f8bf61967650c23e3))
* resolve cancellation pipeline failures ([852bcc6](https://github.com/Reaparr/Reaparr/commit/852bcc6f100e9d84656a48fdb33abe67e62c019b))
* **Web-UI:** Restore server access refresh flow ([f30cd32](https://github.com/Reaparr/Reaparr/commit/f30cd3279b448360dc0b56e2bd41c0afa8fd8f59))
* **WebAPI:** Restore transient download retries ([6c2c844](https://github.com/Reaparr/Reaparr/commit/6c2c8448f222f4a6f260c353ff277d2a09e39e3c))
* **data:** return results from serialized transactions ([22a6669](https://github.com/Reaparr/Reaparr/commit/22a66696b289ba7f8af8f3cbf96348e0d951bcfa))
* **WebAPI:** Show pending comparison state while queued ([c2d6b51](https://github.com/Reaparr/Reaparr/commit/c2d6b519da4cc2e7949e7185796b41071e341553))
* **Web-UI:** Stabilize comparison details dialog rows ([c54bb07](https://github.com/Reaparr/Reaparr/commit/c54bb07550bf81da28bbcc1dd2b0fb5513a9e86e))
* **WebAPI:** Support shared in-memory SQLite databases ([607bce1](https://github.com/Reaparr/Reaparr/commit/607bce1b2b7c3d60644be4d7a5f91ba70f4f692f))
* **WebAPI:** Update cancellation handling and improve unit tests for download tasks recovery ([d6f0401](https://github.com/Reaparr/Reaparr/commit/d6f0401f0f1bc4bbb269affe8fc7778ea90d9e77))
* **WebAPI:** Update time remaining calculation for moving download tasks ([ca02598](https://github.com/Reaparr/Reaparr/commit/ca02598a79a0edd7c0c278fa6e82ee57d26666ad))


### Features

* **WebAPI:** Add comparison state to TV show detail endpoint ([b45d315](https://github.com/Reaparr/Reaparr/commit/b45d3154dd0d8a5be1860bf2f2af295cf36cbcec))
* **WebAPI:** Add ComparisonState filter for library comparison ([8aafbc6](https://github.com/Reaparr/Reaparr/commit/8aafbc6db1bd3fe7a1edd04d3588b2f5655638c7))
* **WebAPI:** Add library enable/disable support ([52a38b4](https://github.com/Reaparr/Reaparr/commit/52a38b48cf6487eda1a944ee8887c8cdc596ce0e))
* **Web-UI:** Add media refresh mode dialog ([b456f5b](https://github.com/Reaparr/Reaparr/commit/b456f5b6b2d1eb5539863d0bb7e00380f6412d2e))
* **Web-UI:** Add plex media comparison dialog to showcase what and how you can upgrade a media item ([f184617](https://github.com/Reaparr/Reaparr/commit/f1846177a8c3094cca08bb3625524d752dcda46d))
* **WebAPI:** Add seperate refresh access endpoint for Plex server accounts ([3f1fc47](https://github.com/Reaparr/Reaparr/commit/3f1fc4777dfa28a8a9a343526f33290df77f0f53))
* **Web-UI:** Add the selected destination in the download confirmation dialog next to the download button ([ef7cea5](https://github.com/Reaparr/Reaparr/commit/ef7cea53d1877491fecbbc1010ddf99674610324))
* **Web-UI:** Added a banner when a library has lost access ([5ca5018](https://github.com/Reaparr/Reaparr/commit/5ca50184e8aa6578d3b0acabfcaabf959f3c4171))
* **Web-UI:** Added enable/disable settings for Plex libraries in the server settings ([c25d8c1](https://github.com/Reaparr/Reaparr/commit/c25d8c12d25fe1ce47fb332fb7b015247947aaff))
* **Web-UI:** Added media comparison column to the TvShow detail screen ([02cd546](https://github.com/Reaparr/Reaparr/commit/02cd546658b1af5a83a35f5170afe834bb82136e))
* **Web-UI:** Added media comparison dialog showing what you can upgrade or is missing from your own tv-shows ([1090b1c](https://github.com/Reaparr/Reaparr/commit/1090b1ca581dc1165c1fcae8c4001d267f22c3ad))
* **Web-UI:** Added media comparison filter ([a0a97dc](https://github.com/Reaparr/Reaparr/commit/a0a97dcbda82f0ffdfcad2cb7ee0170048cccb81))
* **Web-UI:** Added movie detail screen so you can see details about the movie before downloading ([1ce622d](https://github.com/Reaparr/Reaparr/commit/1ce622dbc669d1265fee1cdf1b896e7a8848e06b))
* **WebAPI:** Added refresh Plex Account job that will run every 6 hours to check if the Plex account is still valid ([4e96e09](https://github.com/Reaparr/Reaparr/commit/4e96e09d2f2261a655a6b71be961ac47a70e753c))
* **WebAPI:** Library media sync will now sync incrementally and upda… ([#643](https://github.com/Reaparr/Reaparr/issues/643)) ([6660c09](https://github.com/Reaparr/Reaparr/commit/6660c0957ad0000ed89158550a718b68d4a8c48a))
* **WebAPI:** Library media sync will now sync incrementally and update the database only with what has changed by default. This should save SSD writes ([b8827c1](https://github.com/Reaparr/Reaparr/commit/b8827c18a21ee3874a89359c055ac78d66040af2))
* **Web-UI:** Media highlight the last viewed media when navigating ([a1af839](https://github.com/Reaparr/Reaparr/commit/a1af83969e27627ba58a7a4d2096952c04ecf7db))
* **WebAPI:** Send notification to front-end when a Plex library is done with comparing such that the front-end can refresh its data ([068a8dd](https://github.com/Reaparr/Reaparr/commit/068a8dd3ca3bac7a1775234cc29342f8bc8abce4))
* **Web-UI:** Show a yellow alert on Plex library media overview which access has been lost/revoked ([1099677](https://github.com/Reaparr/Reaparr/commit/10996773c92e6f45179560738124cc145ba36232))
* **Web-UI:** Will auto-load the current library comparisions being viewed when the comparison is finished comparing ([8aaff20](https://github.com/Reaparr/Reaparr/commit/8aaff200dda443f641068c5a902052a68c6257ec))


### Performance Improvements

* **WebAPI:** Batch media cache invalidations ([174a67b](https://github.com/Reaparr/Reaparr/commit/174a67b23309bdd7aeb6d4d0c2d3591cc03fcc12))
* **WebAPI:** Implemented performance tuning for Sqlite database to increase performance ([c888965](https://github.com/Reaparr/Reaparr/commit/c8889655b051474c2a904d37dcbc58696434389e))
* **WebAPI:** Only load what is needed to make an incremental Plex library sync ([8d15e62](https://github.com/Reaparr/Reaparr/commit/8d15e628ec25c50af04c023d6e578f72ac8c3dff))
* **WebAPI:** Optimize database queries for comparison state commands ([73607c3](https://github.com/Reaparr/Reaparr/commit/73607c3226e34006d17c40d86b2fe50f152ae07d))
* **WebAPI:** Optimized LibraryComparisonJob to be less DB heavy ([f48973a](https://github.com/Reaparr/Reaparr/commit/f48973ad7097b69d6bca11ae983bc5e836532d5f))
* **WebAPI:** Remove redundant indexes ([6e19006](https://github.com/Reaparr/Reaparr/commit/6e19006e86a70b4ef361a44a7b60c662314898a2))
* **Web-UI:** Resolved an perf issue with translations being deeply reactive ([60fb174](https://github.com/Reaparr/Reaparr/commit/60fb1746a131e755dcca524b74e215b210625142))

# [0.39.0-dev.2](https://github.com/Reaparr/Reaparr/compare/v0.39.0-dev.1...v0.39.0-dev.2) (2026-08-26)


### Bug Fixes

* **WebAPI:** Add UMASK environment variable for group-writable files ([6d43c92](https://github.com/Reaparr/Reaparr/commit/6d43c9246fd5c1e09c4d5581f16675592001b996))
* **Web-UI:** Adjust column widths in downloads table ([41c1a9d](https://github.com/Reaparr/Reaparr/commit/41c1a9d405b09fee8d73b9aeac2faf27c33b288c))
* **Web-UI:** Disable cancel button when deleting a server ([9a027e3](https://github.com/Reaparr/Reaparr/commit/9a027e30e80d27cc0a7c95e35386318cfdc53f4b))
* **WebAPI:** Downloading from a server which has not auth token anymo… ([#649](https://github.com/Reaparr/Reaparr/issues/649)) ([5b7becd](https://github.com/Reaparr/Reaparr/commit/5b7becdf25a5058366d6737ff24a3b53db6ba501))
* **WebAPI:** Downloading from a server which has not auth token anymore will now correctly make as AuthError ([6519804](https://github.com/Reaparr/Reaparr/commit/6519804a9c7651281aeb7d6be8abfadac60cc500))
* **Web-UI:** Enhance download notification translations for TV shows, seasons, and episodes ([3deb5a7](https://github.com/Reaparr/Reaparr/commit/3deb5a788d0db93fc42453e1a23d28b45f669fc9))
* **WebAPI:** Enhance download task retry logic and status handling ([981c712](https://github.com/Reaparr/Reaparr/commit/981c712ea2759866a3643bdf46922b94f2344695))
* **WebAPI:** Enhance media query cache initialization before background jobs ([d6bd17a](https://github.com/Reaparr/Reaparr/commit/d6bd17af40f5883eb290611fca6f7beddcf443a2))
* **WebAPI:** Fix the missing ETA when downloaded files are moved ([49d432f](https://github.com/Reaparr/Reaparr/commit/49d432f76b9b9ae1bd8199a65c3f1958a4065ceb))
* **Web-UI:** Fixed the clear completion dialog clearing the wrong Download table of completed download tasks ([c198a5c](https://github.com/Reaparr/Reaparr/commit/c198a5c33bbd356ab679c17c7db4b2cc8f195018))
* **Web-UI:** Fixed the media overview not returning to the last scroll position ([793bb4a](https://github.com/Reaparr/Reaparr/commit/793bb4ad6c48b533af7dcf90a269b9bcf68b82da))
* **Web-UI:** Normalize scrollbar styling ([d03a2af](https://github.com/Reaparr/Reaparr/commit/d03a2afa8f0ec11e5de4ce99c9572dbd4e740bb1))
* **WebAPI:** Optimize Plex server deletion logic ([f501fb4](https://github.com/Reaparr/Reaparr/commit/f501fb47e1d0bcf54bd455baeda6e2b742cc42c9))
* **WebAPI:** Re-implement retry logic for download tasks especially when the connection is poor ([646b805](https://github.com/Reaparr/Reaparr/commit/646b805433607545f52832b3c4b885861b845b05))
* **Web-UI:** Restore server access refresh flow ([f30cd32](https://github.com/Reaparr/Reaparr/commit/f30cd3279b448360dc0b56e2bd41c0afa8fd8f59))
* **WebAPI:** Restore transient download retries ([6c2c844](https://github.com/Reaparr/Reaparr/commit/6c2c8448f222f4a6f260c353ff277d2a09e39e3c))
* **WebAPI:** Update time remaining calculation for moving download tasks ([ca02598](https://github.com/Reaparr/Reaparr/commit/ca02598a79a0edd7c0c278fa6e82ee57d26666ad))


### Features

* **WebAPI:** Add seperate refresh access endpoint for Plex server accounts ([3f1fc47](https://github.com/Reaparr/Reaparr/commit/3f1fc4777dfa28a8a9a343526f33290df77f0f53))
* **Web-UI:** Add the selected destination in the download confirmation dialog next to the download button ([ef7cea5](https://github.com/Reaparr/Reaparr/commit/ef7cea53d1877491fecbbc1010ddf99674610324))
* **Web-UI:** Media highlight the last viewed media when navigating ([a1af839](https://github.com/Reaparr/Reaparr/commit/a1af83969e27627ba58a7a4d2096952c04ecf7db))

# [0.39.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.38.3...v0.39.0-dev.1) (2026-08-19)


### Bug Fixes

* **WebAPI:** Align ToParentState Missing/Partial semantics and test matching ([795a281](https://github.com/Reaparr/Reaparr/commit/795a2810ab56ab8ea5af946eec4e57f23f278e8c))
* apply CodeRabbit auto-fixes ([3bf6754](https://github.com/Reaparr/Reaparr/commit/3bf67549430e52c7f0d81dbefff2290013589457))
* **WebAPI:** Auto cancel a Plex Library when the access token is invalidated mid-run ([c418332](https://github.com/Reaparr/Reaparr/commit/c4183329ac9bbbbe086bf89cb636e73b371f6450))
* **WebAPI:** avoid duplicate queued jobs ([948794f](https://github.com/Reaparr/Reaparr/commit/948794f27dfe05f2e8c9fec6ae4becf44b132dc3))
* **Web-UI:** Correct store import usage ([f1bc11e](https://github.com/Reaparr/Reaparr/commit/f1bc11edd99170258e30d8a2d1dc950b03067f73))
* **WebAPI:** Correct TV comparison state filtering ([a9e547d](https://github.com/Reaparr/Reaparr/commit/a9e547dfeef2eea3ccdbf2ea39da59f1062df070))
* **WebAPI:** Deduplicate Plex library refresh rows ([d38720d](https://github.com/Reaparr/Reaparr/commit/d38720d6c6d058be070afc0fb9a08dd7f22b8f28))
* **Web-UI:** Display ETA in library media sync dialog ([0f0e163](https://github.com/Reaparr/Reaparr/commit/0f0e16356eacd744519b7055ff405cfb8cd76d84))
* **WebAPI:** Exclude disabled libraries from comparison queueing in SetServerOwned ([9b492c7](https://github.com/Reaparr/Reaparr/commit/9b492c70779aa5e692dbe672608e378a3b3260a4))
* **WebAPI:** Fix concurrency group to prevent reusable workflow job cancellation ([9b12d93](https://github.com/Reaparr/Reaparr/commit/9b12d934de5bea62523791b10ef08bf197ae688e))
* **WebAPI:** Fix exception: resume only when the Direct Download snapshot contains at least one chunk ([051cd2f](https://github.com/Reaparr/Reaparr/commit/051cd2f014c05e4788d78f9ee793b00dc8d3c537))
* **Web-UI:** Fix poster hover overlay for items with missing thumbnails ([cce751b](https://github.com/Reaparr/Reaparr/commit/cce751badc02995d470d4518cc04e16ba12befa1))
* **WebAPI:** Fix stopping scheduler first ([bfab6d0](https://github.com/Reaparr/Reaparr/commit/bfab6d01e9a18acf24a80a8bead44322f2474c29))
* **Web-UI:** Fix the download confirmation destination menu not working when there are no custom paths ([6233562](https://github.com/Reaparr/Reaparr/commit/62335624099ade7df12a22d31c339f33c3ff3fe1))
* **Web-UI:** Fix the flashing of not synced media in media overview while it was still loading ([ab0bbca](https://github.com/Reaparr/Reaparr/commit/ab0bbcaef933fe0955d5667a15b27418fa5090f7))
* **WebAPI:** Fixed an exceptions when a disabled Plex library is re-synced ([13c08ad](https://github.com/Reaparr/Reaparr/commit/13c08ad22b43a4d7ea6215f523c6a3d03fa7b0d5))
* **WebAPI:** Fixed an Plex server returning an unauthorized response when loading thumbnails ([0974078](https://github.com/Reaparr/Reaparr/commit/09740789bb7c12287e87207cad5e6cd5621bc34c))
* **WebAPI:** Fixed incorrect default Plex library destination assinged to Music and Photo's libraries ([432b3aa](https://github.com/Reaparr/Reaparr/commit/432b3aaabad5eb215296db3d81826e7fb48ff693))
* **Web-UI:** Fixed missing progress when the CheckAllConnectionsStatusByPlexServerJob runs in the dialog ([fc79563](https://github.com/Reaparr/Reaparr/commit/fc7956331d8b127fcf6974a47e2b16df20134d57))
* **Web-UI:** Fixed the issue where all Plex servers were shown when re-syncing the Plex Libraries from the Plex Server settings ([cba0f76](https://github.com/Reaparr/Reaparr/commit/cba0f76b61ea6d63b3a9e091b88cf86ccb43a7bf))
* **WebAPI:** Fixed the missing quality options in the media filter ([89aed96](https://github.com/Reaparr/Reaparr/commit/89aed9616dafb55b530ddc94718d4d821b4d0f9f))
* **Web-UI:** Fixed the overflow of long titles which now dynamicy sizes the title based on its length in media posters ([10370b2](https://github.com/Reaparr/Reaparr/commit/10370b2d4e228ca506ed1aa31a025679083673ed))
* **Web-UI:** Fixed the Plex account refresh menu showing all accounts as loading when only 1 account has been requested to be refreshed ([56e008d](https://github.com/Reaparr/Reaparr/commit/56e008d2a1b40408fd23bf14c001a08f9b9dd969))
* **WebAPI:** Fixed tv-show/season download task not showing the total ETA ([2dc326a](https://github.com/Reaparr/Reaparr/commit/2dc326a52f4febb310fd30a8d9082218d5fb02ea))
* **WebAPI:** Flatten comparison detail episodes ([4440133](https://github.com/Reaparr/Reaparr/commit/444013385cb934dff11b23b09c8779c4c78d0956))
* **WebAPI:** Handle empty thumbnail responses ([5fb8557](https://github.com/Reaparr/Reaparr/commit/5fb85577426fa79e13c8d1978f5cdcbca85de6d4))
* **WebAPI:** Handle LibrarySync job cancellation when state changes during deletion ([ad54f0d](https://github.com/Reaparr/Reaparr/commit/ad54f0d0e4005a70f18d64b0906f3651022f9dd6))
* **WebAPI:** Improve cancellation handling in download tasks ([d1c2be9](https://github.com/Reaparr/Reaparr/commit/d1c2be971bb2110d7ae8025421c898b5a4d239da))
* **WebAPI:** Increase database retry interval for Quartz jobs ([226485c](https://github.com/Reaparr/Reaparr/commit/226485c50bca40aba7a75b14120f649350a1e44c))
* **background-jobs:** isolate TickerQ execution context ([28c0fc8](https://github.com/Reaparr/Reaparr/commit/28c0fc8ac2e0be0debc8e2a85bed5c09fdb0e88b))
* **WebAPI:** Mark library sync as completed before continiung with comparision job ([c8d794c](https://github.com/Reaparr/Reaparr/commit/c8d794cf5f205f19b86368fc985e1ebddf4b3dce))
* **Web-UI:** Only show relevant library sync jobs in the SyncServerMediaDialog.vue when opened ([4222ed1](https://github.com/Reaparr/Reaparr/commit/4222ed1eb28fcb6bcdb6e5fca67e08fc7a035437))
* **WebAPI:** Only use Plex accounts that are still valid ([e297942](https://github.com/Reaparr/Reaparr/commit/e297942cd02d52662ea68b38f12bbadc91edd353))
* **WebAPI:** persist Plex token validation state ([e00bfce](https://github.com/Reaparr/Reaparr/commit/e00bfce566b812b869afeab256da4738d226ed54))
* preserve reparented TV hierarchy during sync ([b949f3c](https://github.com/Reaparr/Reaparr/commit/b949f3cca2e20233cb79cc9348ce2548630e3e48))
* **WebAPI:** Prevent duplicate library comparison job triggers ([588a1bc](https://github.com/Reaparr/Reaparr/commit/588a1bc0d1fe28615b474428f7957f3f2f188c62))
* **WebAPI:** Prevent duplicate library sync execution ([d152b8c](https://github.com/Reaparr/Reaparr/commit/d152b8c37d4876ec991b3233806d86091d7cb218))
* **Web-UI:** Prevent empty media flash during filter refresh ([721a761](https://github.com/Reaparr/Reaparr/commit/721a7614ba0efff87ce27b63e770379c7365baeb))
* **WebAPI:** Project TV show detail comparison state ([3320857](https://github.com/Reaparr/Reaparr/commit/3320857afa3f0dcbb27c2cea48800565dbae1a09))
* **WebAPI:** queue sync for changed plex libraries ([1b89ea0](https://github.com/Reaparr/Reaparr/commit/1b89ea097f2b45cecfa40c43558eff5c19cd90cf))
* **WebAPI:** Recompute TV library sync metrics ([ce50624](https://github.com/Reaparr/Reaparr/commit/ce50624814314377942e43414b31dc1542343d54))
* **WebAPI:** Remove concurrency block to fix reusable workflow job cancellation ([9d27992](https://github.com/Reaparr/Reaparr/commit/9d279922f9dcc122182ab1f1f6fd90d0667a08c5))
* **WebAPI:** Remove library access for revoked servers ([94308a6](https://github.com/Reaparr/Reaparr/commit/94308a67475a81673d671f79a3128398026bcdca))
* **Web-UI:** Requeue enabled unsynced libraries ([36d7da1](https://github.com/Reaparr/Reaparr/commit/36d7da14c2ac443a15afa2f38cbfcf8de80bb926))
* **WebAPI:** Requeue enabled unsynced libraries ([c213405](https://github.com/Reaparr/Reaparr/commit/c21340572b113a24daaad26c4148e431b3ebde20))
* **WebAPI:** Require requests for queued background jobs ([ae0d9e3](https://github.com/Reaparr/Reaparr/commit/ae0d9e3757ecd1ed0a179e92dfa9d01524af76df))
* **Web-UI:** Reset media navigation indexes on query change ([ed0f5c5](https://github.com/Reaparr/Reaparr/commit/ed0f5c5eec8a01b29dd0843f8bf61967650c23e3))
* resolve cancellation pipeline failures ([852bcc6](https://github.com/Reaparr/Reaparr/commit/852bcc6f100e9d84656a48fdb33abe67e62c019b))
* **data:** return results from serialized transactions ([22a6669](https://github.com/Reaparr/Reaparr/commit/22a66696b289ba7f8af8f3cbf96348e0d951bcfa))
* **WebAPI:** Show pending comparison state while queued ([c2d6b51](https://github.com/Reaparr/Reaparr/commit/c2d6b519da4cc2e7949e7185796b41071e341553))
* **Web-UI:** Stabilize comparison details dialog rows ([c54bb07](https://github.com/Reaparr/Reaparr/commit/c54bb07550bf81da28bbcc1dd2b0fb5513a9e86e))
* **WebAPI:** Support shared in-memory SQLite databases ([607bce1](https://github.com/Reaparr/Reaparr/commit/607bce1b2b7c3d60644be4d7a5f91ba70f4f692f))
* **WebAPI:** Update cancellation handling and improve unit tests for download tasks recovery ([d6f0401](https://github.com/Reaparr/Reaparr/commit/d6f0401f0f1bc4bbb269affe8fc7778ea90d9e77))


### Features

* **WebAPI:** Add comparison state to TV show detail endpoint ([b45d315](https://github.com/Reaparr/Reaparr/commit/b45d3154dd0d8a5be1860bf2f2af295cf36cbcec))
* **WebAPI:** Add ComparisonState filter for library comparison ([8aafbc6](https://github.com/Reaparr/Reaparr/commit/8aafbc6db1bd3fe7a1edd04d3588b2f5655638c7))
* **WebAPI:** Add library enable/disable support ([52a38b4](https://github.com/Reaparr/Reaparr/commit/52a38b48cf6487eda1a944ee8887c8cdc596ce0e))
* **Web-UI:** Add media refresh mode dialog ([b456f5b](https://github.com/Reaparr/Reaparr/commit/b456f5b6b2d1eb5539863d0bb7e00380f6412d2e))
* **Web-UI:** Add plex media comparison dialog to showcase what and how you can upgrade a media item ([f184617](https://github.com/Reaparr/Reaparr/commit/f1846177a8c3094cca08bb3625524d752dcda46d))
* **Web-UI:** Added a banner when a library has lost access ([5ca5018](https://github.com/Reaparr/Reaparr/commit/5ca50184e8aa6578d3b0acabfcaabf959f3c4171))
* **Web-UI:** Added enable/disable settings for Plex libraries in the server settings ([c25d8c1](https://github.com/Reaparr/Reaparr/commit/c25d8c12d25fe1ce47fb332fb7b015247947aaff))
* **Web-UI:** Added media comparison column to the TvShow detail screen ([02cd546](https://github.com/Reaparr/Reaparr/commit/02cd546658b1af5a83a35f5170afe834bb82136e))
* **Web-UI:** Added media comparison dialog showing what you can upgrade or is missing from your own tv-shows ([1090b1c](https://github.com/Reaparr/Reaparr/commit/1090b1ca581dc1165c1fcae8c4001d267f22c3ad))
* **Web-UI:** Added media comparison filter ([a0a97dc](https://github.com/Reaparr/Reaparr/commit/a0a97dcbda82f0ffdfcad2cb7ee0170048cccb81))
* **Web-UI:** Added movie detail screen so you can see details about the movie before downloading ([1ce622d](https://github.com/Reaparr/Reaparr/commit/1ce622dbc669d1265fee1cdf1b896e7a8848e06b))
* **WebAPI:** Added refresh Plex Account job that will run every 6 hours to check if the Plex account is still valid ([4e96e09](https://github.com/Reaparr/Reaparr/commit/4e96e09d2f2261a655a6b71be961ac47a70e753c))
* **WebAPI:** Library media sync will now sync incrementally and upda… ([#643](https://github.com/Reaparr/Reaparr/issues/643)) ([6660c09](https://github.com/Reaparr/Reaparr/commit/6660c0957ad0000ed89158550a718b68d4a8c48a))
* **WebAPI:** Library media sync will now sync incrementally and update the database only with what has changed by default. This should save SSD writes ([b8827c1](https://github.com/Reaparr/Reaparr/commit/b8827c18a21ee3874a89359c055ac78d66040af2))
* **WebAPI:** Send notification to front-end when a Plex library is done with comparing such that the front-end can refresh its data ([068a8dd](https://github.com/Reaparr/Reaparr/commit/068a8dd3ca3bac7a1775234cc29342f8bc8abce4))
* **Web-UI:** Show a yellow alert on Plex library media overview which access has been lost/revoked ([1099677](https://github.com/Reaparr/Reaparr/commit/10996773c92e6f45179560738124cc145ba36232))
* **Web-UI:** Will auto-load the current library comparisions being viewed when the comparison is finished comparing ([8aaff20](https://github.com/Reaparr/Reaparr/commit/8aaff200dda443f641068c5a902052a68c6257ec))


### Performance Improvements

* **WebAPI:** Batch media cache invalidations ([174a67b](https://github.com/Reaparr/Reaparr/commit/174a67b23309bdd7aeb6d4d0c2d3591cc03fcc12))
* **WebAPI:** Implemented performance tuning for Sqlite database to increase performance ([c888965](https://github.com/Reaparr/Reaparr/commit/c8889655b051474c2a904d37dcbc58696434389e))
* **WebAPI:** Only load what is needed to make an incremental Plex library sync ([8d15e62](https://github.com/Reaparr/Reaparr/commit/8d15e628ec25c50af04c023d6e578f72ac8c3dff))
* **WebAPI:** Optimize database queries for comparison state commands ([73607c3](https://github.com/Reaparr/Reaparr/commit/73607c3226e34006d17c40d86b2fe50f152ae07d))
* **WebAPI:** Optimized LibraryComparisonJob to be less DB heavy ([f48973a](https://github.com/Reaparr/Reaparr/commit/f48973ad7097b69d6bca11ae983bc5e836532d5f))
* **WebAPI:** Remove redundant indexes ([6e19006](https://github.com/Reaparr/Reaparr/commit/6e19006e86a70b4ef361a44a7b60c662314898a2))
* **Web-UI:** Resolved an perf issue with translations being deeply reactive ([60fb174](https://github.com/Reaparr/Reaparr/commit/60fb1746a131e755dcca524b74e215b210625142))

## [0.38.3](https://github.com/Reaparr/Reaparr/compare/v0.38.2...v0.38.3) (2026-07-20)


### Bug Fixes

* **WebAPI:** Add correct DbMetadata to QuartzSqliteConnectionProvider ([b553ed9](https://github.com/Reaparr/Reaparr/commit/b553ed91e83a9df50f21b814f4b2b23f90461d7b))
* **WebAPI:** Apply SQLite WAL and busy_timeout PRAGMAs to Quartz ADO.… ([#620](https://github.com/Reaparr/Reaparr/issues/620)) ([fcebb9a](https://github.com/Reaparr/Reaparr/commit/fcebb9acbbe7f98063b4a3c690bae7a65e039f51))
* **WebAPI:** Apply SQLite WAL and busy_timeout PRAGMAs to Quartz ADO.NET connections ([35e087e](https://github.com/Reaparr/Reaparr/commit/35e087e4d6fc4337ee570df6e38a97b5afbe01d0))
* **Web-UI:** Fix 2FA verification code pop-up not showing and instead telling the user their credentials are invalid ([a811e1d](https://github.com/Reaparr/Reaparr/commit/a811e1d40a3e4ed63086f2953cf05b058953ad6f))
* **WebAPI:** Fix connections not completing when they time-out ([68f91c7](https://github.com/Reaparr/Reaparr/commit/68f91c74b7b65001797f5e8d8d21331985d48844))
* **Web-UI:** Fix the Plex server connectable count, it will now show a Plex server finished when connectable or all fail ([1b27097](https://github.com/Reaparr/Reaparr/commit/1b27097a2945b10cc0c1d1cdb950ca185594e5d1))
* **Web-UI:** Fixed the invalid verification code input for 2FA not showing the validity ([7d80657](https://github.com/Reaparr/Reaparr/commit/7d80657da217b3326a1252443d66026323b3752f))
* **WebAPI:** Prevent metadata insert races ([f1d0b4e](https://github.com/Reaparr/Reaparr/commit/f1d0b4e945ba186d23f498504185edfbba573cd0))
* **WebAPI:** Use DbContext factory for Plex inspection ([0bb1c87](https://github.com/Reaparr/Reaparr/commit/0bb1c871d96ed743a853123397d321961ef898a2))

## [0.38.3-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.38.2...v0.38.3-dev.1) (2026-07-20)


### Bug Fixes

* **WebAPI:** Add correct DbMetadata to QuartzSqliteConnectionProvider ([b553ed9](https://github.com/Reaparr/Reaparr/commit/b553ed91e83a9df50f21b814f4b2b23f90461d7b))
* **WebAPI:** Apply SQLite WAL and busy_timeout PRAGMAs to Quartz ADO.… ([#620](https://github.com/Reaparr/Reaparr/issues/620)) ([fcebb9a](https://github.com/Reaparr/Reaparr/commit/fcebb9acbbe7f98063b4a3c690bae7a65e039f51))
* **WebAPI:** Apply SQLite WAL and busy_timeout PRAGMAs to Quartz ADO.NET connections ([35e087e](https://github.com/Reaparr/Reaparr/commit/35e087e4d6fc4337ee570df6e38a97b5afbe01d0))
* **Web-UI:** Fix 2FA verification code pop-up not showing and instead telling the user their credentials are invalid ([a811e1d](https://github.com/Reaparr/Reaparr/commit/a811e1d40a3e4ed63086f2953cf05b058953ad6f))
* **WebAPI:** Fix connections not completing when they time-out ([68f91c7](https://github.com/Reaparr/Reaparr/commit/68f91c74b7b65001797f5e8d8d21331985d48844))
* **Web-UI:** Fix the Plex server connectable count, it will now show a Plex server finished when connectable or all fail ([1b27097](https://github.com/Reaparr/Reaparr/commit/1b27097a2945b10cc0c1d1cdb950ca185594e5d1))
* **Web-UI:** Fixed the invalid verification code input for 2FA not showing the validity ([7d80657](https://github.com/Reaparr/Reaparr/commit/7d80657da217b3326a1252443d66026323b3752f))
* **WebAPI:** Prevent metadata insert races ([f1d0b4e](https://github.com/Reaparr/Reaparr/commit/f1d0b4e945ba186d23f498504185edfbba573cd0))
* **WebAPI:** Use DbContext factory for Plex inspection ([0bb1c87](https://github.com/Reaparr/Reaparr/commit/0bb1c871d96ed743a853123397d321961ef898a2))

## [0.38.2](https://github.com/Reaparr/Reaparr/compare/v0.38.1...v0.38.2) (2026-07-19)


### Bug Fixes

* **WebAPI:** Added resillience to the save changes to auto retry when getting busy signals ([bf9e467](https://github.com/Reaparr/Reaparr/commit/bf9e467dcaf5f11116442dd7264179eefe1dd55e))
* **WebAPI:** Fixed TvShow, Season and Episode not responding to Download task commands ([2c06a39](https://github.com/Reaparr/Reaparr/commit/2c06a39390c6f38c72792e471ad36b4d6480ed68))
* **WebAPI:** Handle DbUpdateException wrapping a SQLite busy error in retry loops ([4c346da](https://github.com/Reaparr/Reaparr/commit/4c346da13303205354d795e76a9e6f3f2e019eca))
* **WebAPI:** Implemented EntityFrameworkCore.Sqlite.Concurrency to resolve sqlite busy errors ([dfb5d5c](https://github.com/Reaparr/Reaparr/commit/dfb5d5ce1439009d7f458a1307d097619c485c4d))
* **Web-UI:** Open directory browser when adding folder paths ([ea7e5a1](https://github.com/Reaparr/Reaparr/commit/ea7e5a10d424502815599e932983468808b36403))
* **WebAPI:** Prevent infinite recursion when MediaQueryCache snapshot build fails ([9e9af05](https://github.com/Reaparr/Reaparr/commit/9e9af05c3ae6b55c5947605591402071a270c42f))
* **Web-UI:** Replace direct clipboard API with VueUse clipboard for l… ([#615](https://github.com/Reaparr/Reaparr/issues/615)) ([c2442e7](https://github.com/Reaparr/Reaparr/commit/c2442e7100d161d7d63d83441aaef642c3caa91a))
* **Web-UI:** Replace direct clipboard API with VueUse clipboard for log viewer ([ef2bc52](https://github.com/Reaparr/Reaparr/commit/ef2bc5283b26af8e7ce851ace05a3e13591dde8c))
* **WebAPI:** Resolve sqlite vulnerability warning ([fe45386](https://github.com/Reaparr/Reaparr/commit/fe4538619b1b82f7066dc8e56b3bf9256558cb36))
* **WebAPI:** Throttle Plex library sync scheduling and prevent multiple libraries from syncing in the same Plex server at the same time ([647c6e4](https://github.com/Reaparr/Reaparr/commit/647c6e487fc0e450efd4f045a5a436c1a49653ca))


### Performance Improvements

* **WebAPI:** Increase SQLite busy_timeout to 120s and max retries to 8 ([d6404ff](https://github.com/Reaparr/Reaparr/commit/d6404ffe344e182725f6770b2377871fe46c1422))

## [0.38.2-dev.2](https://github.com/Reaparr/Reaparr/compare/v0.38.2-dev.1...v0.38.2-dev.2) (2026-07-19)


### Bug Fixes

* **WebAPI:** Fixed TvShow, Season and Episode not responding to Download task commands ([2c06a39](https://github.com/Reaparr/Reaparr/commit/2c06a39390c6f38c72792e471ad36b4d6480ed68))
* **WebAPI:** Implemented EntityFrameworkCore.Sqlite.Concurrency to resolve sqlite busy errors ([dfb5d5c](https://github.com/Reaparr/Reaparr/commit/dfb5d5ce1439009d7f458a1307d097619c485c4d))
* **Web-UI:** Replace direct clipboard API with VueUse clipboard for l… ([#615](https://github.com/Reaparr/Reaparr/issues/615)) ([c2442e7](https://github.com/Reaparr/Reaparr/commit/c2442e7100d161d7d63d83441aaef642c3caa91a))
* **Web-UI:** Replace direct clipboard API with VueUse clipboard for log viewer ([ef2bc52](https://github.com/Reaparr/Reaparr/commit/ef2bc5283b26af8e7ce851ace05a3e13591dde8c))
* **WebAPI:** Resolve sqlite vulnerability warning ([fe45386](https://github.com/Reaparr/Reaparr/commit/fe4538619b1b82f7066dc8e56b3bf9256558cb36))
* **WebAPI:** Throttle Plex library sync scheduling and prevent multiple libraries from syncing in the same Plex server at the same time ([647c6e4](https://github.com/Reaparr/Reaparr/commit/647c6e487fc0e450efd4f045a5a436c1a49653ca))

## [0.38.2-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.38.1...v0.38.2-dev.1) (2026-07-16)


### Bug Fixes

* **WebAPI:** Added resillience to the save changes to auto retry when getting busy signals ([bf9e467](https://github.com/Reaparr/Reaparr/commit/bf9e467dcaf5f11116442dd7264179eefe1dd55e))
* **WebAPI:** Handle DbUpdateException wrapping a SQLite busy error in retry loops ([4c346da](https://github.com/Reaparr/Reaparr/commit/4c346da13303205354d795e76a9e6f3f2e019eca))
* **Web-UI:** Open directory browser when adding folder paths ([ea7e5a1](https://github.com/Reaparr/Reaparr/commit/ea7e5a10d424502815599e932983468808b36403))
* **WebAPI:** Prevent infinite recursion when MediaQueryCache snapshot build fails ([9e9af05](https://github.com/Reaparr/Reaparr/commit/9e9af05c3ae6b55c5947605591402071a270c42f))


### Performance Improvements

* **WebAPI:** Increase SQLite busy_timeout to 120s and max retries to 8 ([d6404ff](https://github.com/Reaparr/Reaparr/commit/d6404ffe344e182725f6770b2377871fe46c1422))

## [0.38.1](https://github.com/Reaparr/Reaparr/compare/v0.38.0...v0.38.1) (2026-07-11)


### Bug Fixes

* **WebAPI:** Bypass media cache for single-library queries, use only for All view ([18558b0](https://github.com/Reaparr/Reaparr/commit/18558b0b9c0a728d03844db3c9c45598b6b6cdf1))
* **WebAPI:** Cap download memory buffer at 50MB to prevent OOM on large files. Should prevent memory issues ([e9264fe](https://github.com/Reaparr/Reaparr/commit/e9264fe24f2dee878ca0fb3027403a1d13906eb6))
* **downloads:** detect storage errors instead of generic DownloadClientError ([b9a280b](https://github.com/Reaparr/Reaparr/commit/b9a280b86dfa4a333ab6cd4235f0cc31ea6f835e)), closes [#609](https://github.com/Reaparr/Reaparr/issues/609)
* **Web-UI:** Fix cache retry countdown loop and error visibility ([253ab18](https://github.com/Reaparr/Reaparr/commit/253ab18c7eae9c533a6c1b77110d02ec99532a3f))
* **Web-UI:** Keep loading spinner during library refresh until data arrives ([545bfd4](https://github.com/Reaparr/Reaparr/commit/545bfd441b66e65d2549b2d9198dbc8a5d755138))
* **cache:** prevent stale snapshot builds from clearing dirty flag ([0cab8e6](https://github.com/Reaparr/Reaparr/commit/0cab8e6d0d000a40d15d0742a97feda42dbfb0c7))
* **WebAPI:** Replace cache-doom-loop with stale-while-revalidate and suppress invalidation during sync storms ([e7ccae1](https://github.com/Reaparr/Reaparr/commit/e7ccae19bc54bd0d19cc88eca32d63070935048c))
* **file-system:** resolve UNC path rejection when checking available disk space ([ef80c6d](https://github.com/Reaparr/Reaparr/commit/ef80c6dac98cc38b83c964692eff423e77187b78)), closes [#609](https://github.com/Reaparr/Reaparr/issues/609)
* **Web-UI:** Set loading in $reset to prevent empty-state flash on library switch ([2e96b1b](https://github.com/Reaparr/Reaparr/commit/2e96b1b682b6a4715398176323cf34835111ce42))
* **Web-UI:** Set loading state immediately on library init to prevent empty-state flash ([d319ee0](https://github.com/Reaparr/Reaparr/commit/d319ee0aa4f7fc33bea4e2ad674c0970131e9554))
* **Web-UI:** Show server error state and auto-retry on 503 cache warmup with countdown ([a8bf195](https://github.com/Reaparr/Reaparr/commit/a8bf195448ae39f605a79fd1c264550bca5b766b))
* **logging:** strip ANSI escape codes from console output when redirected ([1b34d1d](https://github.com/Reaparr/Reaparr/commit/1b34d1d24868cead0e090b41b6e4028c04df30f7)), closes [#609](https://github.com/Reaparr/Reaparr/issues/609)

## [0.38.1-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.38.0...v0.38.1-dev.1) (2026-07-11)


### Bug Fixes

* **WebAPI:** Bypass media cache for single-library queries, use only for All view ([18558b0](https://github.com/Reaparr/Reaparr/commit/18558b0b9c0a728d03844db3c9c45598b6b6cdf1))
* **WebAPI:** Cap download memory buffer at 50MB to prevent OOM on large files. Should prevent memory issues ([e9264fe](https://github.com/Reaparr/Reaparr/commit/e9264fe24f2dee878ca0fb3027403a1d13906eb6))
* **downloads:** detect storage errors instead of generic DownloadClientError ([b9a280b](https://github.com/Reaparr/Reaparr/commit/b9a280b86dfa4a333ab6cd4235f0cc31ea6f835e)), closes [#609](https://github.com/Reaparr/Reaparr/issues/609)
* **Web-UI:** Fix cache retry countdown loop and error visibility ([253ab18](https://github.com/Reaparr/Reaparr/commit/253ab18c7eae9c533a6c1b77110d02ec99532a3f))
* **Web-UI:** Keep loading spinner during library refresh until data arrives ([545bfd4](https://github.com/Reaparr/Reaparr/commit/545bfd441b66e65d2549b2d9198dbc8a5d755138))
* **cache:** prevent stale snapshot builds from clearing dirty flag ([0cab8e6](https://github.com/Reaparr/Reaparr/commit/0cab8e6d0d000a40d15d0742a97feda42dbfb0c7))
* **WebAPI:** Replace cache-doom-loop with stale-while-revalidate and suppress invalidation during sync storms ([e7ccae1](https://github.com/Reaparr/Reaparr/commit/e7ccae19bc54bd0d19cc88eca32d63070935048c))
* **file-system:** resolve UNC path rejection when checking available disk space ([ef80c6d](https://github.com/Reaparr/Reaparr/commit/ef80c6dac98cc38b83c964692eff423e77187b78)), closes [#609](https://github.com/Reaparr/Reaparr/issues/609)
* **Web-UI:** Set loading in $reset to prevent empty-state flash on library switch ([2e96b1b](https://github.com/Reaparr/Reaparr/commit/2e96b1b682b6a4715398176323cf34835111ce42))
* **Web-UI:** Set loading state immediately on library init to prevent empty-state flash ([d319ee0](https://github.com/Reaparr/Reaparr/commit/d319ee0aa4f7fc33bea4e2ad674c0970131e9554))
* **Web-UI:** Show server error state and auto-retry on 503 cache warmup with countdown ([a8bf195](https://github.com/Reaparr/Reaparr/commit/a8bf195448ae39f605a79fd1c264550bca5b766b))
* **logging:** strip ANSI escape codes from console output when redirected ([1b34d1d](https://github.com/Reaparr/Reaparr/commit/1b34d1d24868cead0e090b41b6e4028c04df30f7)), closes [#609](https://github.com/Reaparr/Reaparr/issues/609)

# [0.38.0](https://github.com/Reaparr/Reaparr/compare/v0.37.0...v0.38.0) (2026-07-11)


### Bug Fixes

* **WebAPI:** Add --channel flag to vpk upload steps to prevent OS auto-detection ([7278c40](https://github.com/Reaparr/Reaparr/commit/7278c40c0c8c369c619b0881afdfadf39fa44a24))
* **WebAPI:** Add donation link to the docker logging at the top ([b116b23](https://github.com/Reaparr/Reaparr/commit/b116b23f5c205445cba891443af6f67f8dbe98de))
* **WebAPI:** Add DownloadQueue retry cooldown ([fae413d](https://github.com/Reaparr/Reaparr/commit/fae413d8e1e45f3c904c653bd5a1f0c0a3349d24))
* **WebAPI:** Add merge option to GitHub upload commands ([c17dbf0](https://github.com/Reaparr/Reaparr/commit/c17dbf02047d7773740e373abd6af864a03b5978))
* **WebAPI:** Add retry cooldown and boot-time queue kick to DownloadQueue ([#586](https://github.com/Reaparr/Reaparr/issues/586)) ([5c412ee](https://github.com/Reaparr/Reaparr/commit/5c412eed2088129201a9c5078dfdf44e1d1dca2f))
* **WebAPI:** Add retry cooldown and boot-time queue kick to DownloadQueue ([8fd13ac](https://github.com/Reaparr/Reaparr/commit/8fd13acb6974e11a12eccba910e3f88fafacde9a))
* **WebAPI:** Add retry cooldown and boot-time queue kick to DownloadQueue ([3050f52](https://github.com/Reaparr/Reaparr/commit/3050f52093d26c6b42b5b7d686c1fdeabbc23c57))
* **WebAPI:** Allow download folder media type none ([5bb25b9](https://github.com/Reaparr/Reaparr/commit/5bb25b9d1a8d993170804bb3847a158a64b092b6))
* **WebAPI:** Auto-retry downloads after ServerUnreachable, Error, DownloadClientError ([#584](https://github.com/Reaparr/Reaparr/issues/584)) ([957ef85](https://github.com/Reaparr/Reaparr/commit/957ef8519fd1a26aebf5cfae3410017da63f9413))
* **WebAPI:** Auto-retry downloads after ServerUnreachable, Error, DownloadClientError ([de67420](https://github.com/Reaparr/Reaparr/commit/de67420dd22ae78d709903e37f5b0dfde8f86e06))
* **WebAPI:** Backfill granted history events ([e767540](https://github.com/Reaparr/Reaparr/commit/e76754098a5be52ae8adece1458ba3055b372314))
* **WebAPI:** Correct all-library alphabet navigation order ([396eea4](https://github.com/Reaparr/Reaparr/commit/396eea4d92627786f3be398ea4f38b79ab9ecf16))
* **WebAPI:** Correct desktop packaging executable names ([9816443](https://github.com/Reaparr/Reaparr/commit/981644382c269370e8bf5b13db28d1ce602bf340))
* **Web-UI:** Correct docker runtime config platform and version baking ([360db11](https://github.com/Reaparr/Reaparr/commit/360db117fbd9a4210d30fb74cf4834735f7fa73e))
* **WebAPI:** Disable downloader disk precheck ([d8b0290](https://github.com/Reaparr/Reaparr/commit/d8b0290e9c5b99e8f7cfce4e63138ab58df06164))
* **WebAPI:** Disable paging for zero page size ([691524e](https://github.com/Reaparr/Reaparr/commit/691524ef58ad92e0622f617f78e9fb05d14ef7ff))
* **Web-UI:** Distinguish between disabled and inaccessible servers ([2039230](https://github.com/Reaparr/Reaparr/commit/20392309764672dcf3f944384366f05979465967))
* **Web-UI:** Enforce auth status and logout consistency ([8020869](https://github.com/Reaparr/Reaparr/commit/802086997e5fbea4029e50928c3f27d4fd6ea446))
* **WebAPI:** enforce init-adduser before reaparr service startup ([7de81cb](https://github.com/Reaparr/Reaparr/commit/7de81cb392c14e2ef1a31f0ef7ed187eacced5b0))
* **WebAPI:** Ensure desktop window is disposed and re-created after closing to background ([ed3e198](https://github.com/Reaparr/Reaparr/commit/ed3e198f085224d58513ff62c0492b2bc4cda684))
* **WebAPI:** Ensure per-runtime release channels and frontend depende… ([#572](https://github.com/Reaparr/Reaparr/issues/572)) ([7b01438](https://github.com/Reaparr/Reaparr/commit/7b014386a6139166cbb473f768efe861cb59a4b0))
* **WebAPI:** Ensure per-runtime release channels and frontend dependency install ([7db5301](https://github.com/Reaparr/Reaparr/commit/7db5301553f6ee3c6b525436d53286a47360a23c))
* **WebAPI:** Ensure Reaparr closes fully when applying the update ([2869197](https://github.com/Reaparr/Reaparr/commit/2869197a9de7f38c9b38df4941f079317990f1f2))
* **WebAPI:** Escape search query values that might mess up the search ([2757865](https://github.com/Reaparr/Reaparr/commit/27578653e9230aa1b6d3ea6ba0e0ed2a78bfbfbe))
* **WebAPI:** Finally fixed a several year old problem where Reaparr would crash the first time and then work afterwards! It now starts up much faster the first time ([f58e989](https://github.com/Reaparr/Reaparr/commit/f58e9891212337082a0669a504f693c0cf3e7e43))
* **WebAPI:** Fix a startup issue on Windows desktop where background jobs were not found ([69ee826](https://github.com/Reaparr/Reaparr/commit/69ee8262b60c077633e40e4e90d8bc9e42da6ae7))
* **WebAPI:** Fix Build unit test dependency wiring ([f0a2da0](https://github.com/Reaparr/Reaparr/commit/f0a2da068bde95bceab87eff1ba5e0b46a28a7b1))
* **WebAPI:** Fix Docker /Config ownership bootstrap for [#578](https://github.com/Reaparr/Reaparr/issues/578) ([6e491a2](https://github.com/Reaparr/Reaparr/commit/6e491a227d283c92c697c1f4eae91b5600a67e3e))
* **WebAPI:** Fix Dockerfile stage parsing ([6ae517e](https://github.com/Reaparr/Reaparr/commit/6ae517ebbbd206b02f49d84c653fc44c0e0cd893))
* **WebAPI:** Fix incorrect job status updates due to missing listeners ([344d642](https://github.com/Reaparr/Reaparr/commit/344d6425be7aee83baaf8c65ada6e28f18dda5e8))
* **WebAPI:** Fix integration test download flow ([1994ace](https://github.com/Reaparr/Reaparr/commit/1994acef27940ee6eedfe22ef451e12818612163))
* **WebAPI:** Fix missing log text in tests ([a5e18e1](https://github.com/Reaparr/Reaparr/commit/a5e18e174e69dc201d63a88bb37f15a7365887ef))
* **WebAPI:** Fix the Reaparr app not exiting on applying update ([e90ba14](https://github.com/Reaparr/Reaparr/commit/e90ba1424071f3220e7b029caaa60160e9927a1c))
* **WebAPI:** Fixed an issue where inaccessible servers would still show up on the home page, this media is now always filtered out ([b4d08a6](https://github.com/Reaparr/Reaparr/commit/b4d08a6f96ee747e269dd466a0ca3f2aac52e91b))
* **WebAPI:** Fixed an issue where the default FolderPaths could not be updated ([23030a9](https://github.com/Reaparr/Reaparr/commit/23030a9fe258c753560dacf8cd0911b776934f40))
* **WebAPI:** Fixed an issue where the logging to log files contained a lot of noise making it unreadable ([8add639](https://github.com/Reaparr/Reaparr/commit/8add639722cdb087cdbebd431f0a82449b8baac1))
* **WebAPI:** Fixed external links not opening the browser when running Reaparr in Desktop mode ([5fce646](https://github.com/Reaparr/Reaparr/commit/5fce646a1f7b961d2c94e37a3646bd63608f83f2))
* **WebAPI:** Fixed new database creation failing due to incorrect seed data ([4365743](https://github.com/Reaparr/Reaparr/commit/43657439f3e2b6657caa83f882ee65b5dc30d7fe))
* **WebAPI:** Fixed PlexLibrary not being sent after a RefreshLibraryMedia ([cb323bc](https://github.com/Reaparr/Reaparr/commit/cb323bcea6091d1d76d3154d0397d4ee80176663))
* **Web-UI:** Fixed some setup page translations not updating when the language is changes ([a7a8b37](https://github.com/Reaparr/Reaparr/commit/a7a8b37a6872f7ce69a949826686d3719123b557))
* **WebAPI:** Fixed some sorting in the media overview to be doubly sorted leading to inconsisten sorting ([ce8475b](https://github.com/Reaparr/Reaparr/commit/ce8475bb6f330b459dbd40fed07dbbe5299285ee))
* **Web-UI:** Fixed the alphabetical order of the Plex libraries in the server drawer, now its movies, then tv-shows then the rest ([e344b0e](https://github.com/Reaparr/Reaparr/commit/e344b0e2f1b95a756925b39351a3ffcd15c8ee36))
* **WebAPI:** Fixed the contentChangedAt being seconds since library createdAt and not a unix since epoch ([19f46c2](https://github.com/Reaparr/Reaparr/commit/19f46c24940aa9819a11f8183eb5f981b61921c5))
* **WebAPI:** Fixed the missing new line between logging ([1ffd5ef](https://github.com/Reaparr/Reaparr/commit/1ffd5efdee7eb885b68d35fa6f542d5cb1a194a1))
* **Web-UI:** Fixed the sorting on MediaTable view ([70fb472](https://github.com/Reaparr/Reaparr/commit/70fb472697d1e7bbfa5ba2b762992bf7bd6139fa))
* **Web-UI:** Guard failed Plex account mutations ([e3bb89a](https://github.com/Reaparr/Reaparr/commit/e3bb89a6aa47f16148b12cd7260e5ec902022bd0))
* **Web-UI:** Guard failed server connection refreshes ([326d56f](https://github.com/Reaparr/Reaparr/commit/326d56f43a145e8c91691a636c362137e2cc4187))
* **WebAPI:** Handle disabled server updates ([c91c8ee](https://github.com/Reaparr/Reaparr/commit/c91c8ee767b78df0957f4b187487774fdc81bfde))
* **Web-UI:** Handle empty job update payloads ([5d89ba8](https://github.com/Reaparr/Reaparr/commit/5d89ba8201631dcbcb38b49a18a3b8bb5b896388))
* **WebAPI:** Handle HTTP retry exceptions ([e797641](https://github.com/Reaparr/Reaparr/commit/e797641b09aa7c4e9ff8c3d24807caa5da55da91))
* **WebAPI:** Handle malformed release tags and improve update check fallback ([1da7d05](https://github.com/Reaparr/Reaparr/commit/1da7d05a4e7de003987a4fba27d120ba78ef56dd))
* **WebAPI:** Handle zero media size fallback ([3f1dee5](https://github.com/Reaparr/Reaparr/commit/3f1dee59cc6b1a036626be5e004d44a3d94f4533))
* **build:** harden desktop packaging filesystem paths ([46dc9bc](https://github.com/Reaparr/Reaparr/commit/46dc9bcda8d62ee3de4fadff07a478da0590990f))
* **Web-UI:** Harden locale selection and i18n guards ([e29e72f](https://github.com/Reaparr/Reaparr/commit/e29e72fb5492b7b5b225f44dffa900cb8934be23))
* **WebAPI:** Harden move download cancellation and job queueing ([efd281f](https://github.com/Reaparr/Reaparr/commit/efd281fd07403fc1ea6254d7019e3d2fcaa7a04c))
* **WebAPI:** Log failures when notifying Radarr and Sonarr on startup ([5ad58e7](https://github.com/Reaparr/Reaparr/commit/5ad58e735558400526b283d1de446207de05723f))
* **frontend:** mark inaccessible media header names ([4feeb97](https://github.com/Reaparr/Reaparr/commit/4feeb97b06d84710e9817a05d4eb681955d69b33))
* **WebAPI:** Normalize SQLite DateTime values to UTC ([ac87642](https://github.com/Reaparr/Reaparr/commit/ac87642271170d22c18eff9fd51b0b37b4f7373e))
* **WebAPI:** Patch vulnerable ASP.NET Core packages ([f5aad38](https://github.com/Reaparr/Reaparr/commit/f5aad380886fa0d9808e1ba56d1ed5a20226bdf4))
* **WebAPI:** Persist verified download size ([166125a](https://github.com/Reaparr/Reaparr/commit/166125a8b8165c0226ba65f75b45d0c7013e4ad7))
* **Web-UI:** Preserve download command failure state ([b42d3cb](https://github.com/Reaparr/Reaparr/commit/b42d3cb112247a059d1ec854103ec3de7e0a7d22))
* **WebAPI:** Preserve Plex library metrics during refresh ([6771d1c](https://github.com/Reaparr/Reaparr/commit/6771d1c57e500b200958bab92f6254efc2385a5a))
* **WebAPI:** Queue inspect jobs with resilient disabled-server filtering ([79b769b](https://github.com/Reaparr/Reaparr/commit/79b769b68b85300f5343a5729af55478d80e7016))
* **WebAPI:** Reconcile missing direct download completion callback ([e344560](https://github.com/Reaparr/Reaparr/commit/e344560e4df7e4408ac96f43d1dc4e708078daf1))
* **WebAPI:** Recover zombie Downloading tasks left over from a crash ([#585](https://github.com/Reaparr/Reaparr/issues/585)) ([650d2aa](https://github.com/Reaparr/Reaparr/commit/650d2aa40c4b0f4c07812fceccd41dc730cb6c62))
* **WebAPI:** Recover zombie Downloading tasks left over from a crash ([35187f1](https://github.com/Reaparr/Reaparr/commit/35187f125523845c850368c5a648cbc991623869))
* **Web-UI:** Redirect to login only on unauthorized ([2d2b52e](https://github.com/Reaparr/Reaparr/commit/2d2b52eccae7399a380a4a87572092d64f74721f))
* **WebAPI:** Refresh desktop ready state per window ([f9d526c](https://github.com/Reaparr/Reaparr/commit/f9d526c8f419f763927464ae2b8023ac453bf13c))
* **Web-UI:** Refresh servers only after successful updates ([faffdd6](https://github.com/Reaparr/Reaparr/commit/faffdd63a52d060f222c671e063db342c7e9d777))
* **data:** rehydrate persisted tv show IDs before season/episode inserts ([da4e1ac](https://github.com/Reaparr/Reaparr/commit/da4e1acae9190d73898ee2063dc2f910414415a1))
* **WebAPI:** Remove Database.EnsureCreated() from DbContext constructor, this was causing errors during unit tests ([26e7d12](https://github.com/Reaparr/Reaparr/commit/26e7d12ae2cf0023e40fe375081ab394ec0597f7))
* **Web-UI:** Remove index column from mediaoverview table, its obsolete ([c2d0a52](https://github.com/Reaparr/Reaparr/commit/c2d0a523d6facec7bba9137240b06e5a1b88d4de))
* **Web-UI:** Reset integration loading state on errors ([d7f615c](https://github.com/Reaparr/Reaparr/commit/d7f615c2fc8c721c57f7adcbcca519a3c3f2a3ac))
* **WebAPI:** Respect client-owned download failure statuses ([ccf8c42](https://github.com/Reaparr/Reaparr/commit/ccf8c42a89a0e91aab97fd5ed00d9dcd6328fa86))
* **WebAPI:** Return conflict for disabled server ([184e962](https://github.com/Reaparr/Reaparr/commit/184e96219d07185bb528ae3c5eb525b379f3c567))
* **WebAPI:** Serialize desktop release uploads ([197d51e](https://github.com/Reaparr/Reaparr/commit/197d51e3f335e2038a4936bbc3fe48d516964903))
* **WebAPI:** Serialize desktop uploads via dedicated job to prevent asset conflicts ([5d8493e](https://github.com/Reaparr/Reaparr/commit/5d8493e8b5b75db30b76c84ee3b8eb47db9ed264))
* **Web-UI:** Set app version and platform when not logged in yet ([fb11391](https://github.com/Reaparr/Reaparr/commit/fb1139164029b7b710e193ccf62f447050de23ae))
* **Web-UI:** Shortend the debounce time from searching from 3 to 1 seconds to make it more reactive ([df3010e](https://github.com/Reaparr/Reaparr/commit/df3010e64b69cb38140bae9e71464964655c13e5))
* **Web-UI:** Show server name on fallback posters ([5490890](https://github.com/Reaparr/Reaparr/commit/549089046ab94c08875a3b9c8d61e6a1dee0ed14))
* **WebAPI:** Skip boot queue kick in integration tests ([57ffea1](https://github.com/Reaparr/Reaparr/commit/57ffea16e8ed22335e18feb9715c593f23b31a3c))
* **WebAPI:** Skip update check if Velopack is not installed in desktop mode ([50cdca1](https://github.com/Reaparr/Reaparr/commit/50cdca11fc58189084d7f1f0bbb42d8979e51278))
* **Web-UI:** Stabilize account dialog validation and save flows ([6d0d4a6](https://github.com/Reaparr/Reaparr/commit/6d0d4a6b35eb0fb9cdfd7c02a067686f3d02e910))
* **WebAPI:** Stabilize DownloadQueue restart integration test ([9c0d78d](https://github.com/Reaparr/Reaparr/commit/9c0d78dfcd4eb1b3eab9ce75b88f6d931099f361))
* **WebAPI:** Stabilize PublicApi torrent tests and clean test logging ([95516fc](https://github.com/Reaparr/Reaparr/commit/95516fc2dac0df357cb54fb07e968d60c55d2194))
* **Web-UI:** Stabilize settings autosave subscriptions ([e7c4a5c](https://github.com/Reaparr/Reaparr/commit/e7c4a5c057f5620d5cfa7d7dd34a8e012a83cd44))
* **Web-UI:** Stop background render loop when animation is disabled ([b521a56](https://github.com/Reaparr/Reaparr/commit/b521a566e26b99f0429622b7bd933bcee98d68ff)), closes [#573](https://github.com/Reaparr/Reaparr/issues/573)
* **Web-UI:** Surface invalid Plex credentials in account dialog ([5067b2c](https://github.com/Reaparr/Reaparr/commit/5067b2cb77fd20f754e9d817bad14e085b4b0ed9))
* **WebAPI:** Update Node.js version and improve CI workflow configurations ([285de8f](https://github.com/Reaparr/Reaparr/commit/285de8f5ff237884917a2eca9ea74b1b5211cf0c))
* **WebAPI:** Update notification messages and Node.js version in release pipeline ([9ff413d](https://github.com/Reaparr/Reaparr/commit/9ff413d2a3b224c13b53e463795a86e08fce191f))
* **WebAPI:** Use per-architecture vpk channels to prevent release asset collisions ([a072f88](https://github.com/Reaparr/Reaparr/commit/a072f883d4b7f6d6ba703cf05b91cee6b4ad8ddb))
* **WebAPI:** Use per-rid release channels for desktop uploads ([3b3122b](https://github.com/Reaparr/Reaparr/commit/3b3122b8386d9f7ef1693947e3ee3341858738ee))
* **docker:** use PUID/PGID ownership for /Config ([#579](https://github.com/Reaparr/Reaparr/issues/579)) ([f5b80ac](https://github.com/Reaparr/Reaparr/commit/f5b80acc0e53337a84b7257a2d7e535660e3ebd4))
* **docker:** use PUID/PGID ownership for /Config ([87b5308](https://github.com/Reaparr/Reaparr/commit/87b53089afa224a6a2f48a630b08717dfa73912b))
* **WebAPI:** Validate setup folder paths by existence ([5314d95](https://github.com/Reaparr/Reaparr/commit/5314d952eced13b8f685ae49283fcaef283f7449)), closes [#599](https://github.com/Reaparr/Reaparr/issues/599)
* **WebAPI:** Verify completed downloads before finishing ([#596](https://github.com/Reaparr/Reaparr/issues/596)) ([be20b8f](https://github.com/Reaparr/Reaparr/commit/be20b8f899f52fb1a166ce768bb1e1fb5e767c01))
* **WebAPI:** Verify completed downloads before finishing ([b1a72e2](https://github.com/Reaparr/Reaparr/commit/b1a72e24ca058b02e40bca3ab4b19e7bfb52c372))
* **WebAPI:** When restarting a DownloadTask, it will refetch the latest media source data ([2befea1](https://github.com/Reaparr/Reaparr/commit/2befea10b949cbeaddc25dc96248f1266e896612))


### Features

* **Web-UI:** Add app update download progress tracking in the update dialog ([c478334](https://github.com/Reaparr/Reaparr/commit/c478334d3c32c6e76abd10755c806b63abaf04ed))
* **WebAPI:** Add desktop build workflow and configuration for multiple platforms like Linux, MacOS and Windows ([e6a036d](https://github.com/Reaparr/Reaparr/commit/e6a036dbb0fa8d8205f0c6190547b6391853f7e7))
* **WebAPI:** Add development middleware to disable authentication through environment variable I_AM_DUMB_SO_DISABLE_AUTHENTICATION ([990aa33](https://github.com/Reaparr/Reaparr/commit/990aa335565e65c3659ef553cc23aad631794348))
* **WebAPI:** Add error dialog on startup if Reaparr in desktop mode fails ([9e82a78](https://github.com/Reaparr/Reaparr/commit/9e82a785ebb596f31339df794d324f1ecf1e1e95))
* **WebAPI:** Add error pop-up dialog when Reaparr fails to start in desktop mode ([d7baf59](https://github.com/Reaparr/Reaparr/commit/d7baf59b8f40ddab0e3da9603ebc21d3c0bd5121))
* **Web-UI:** Add loading indicators for filter menu and alphabet navigation ([84fb489](https://github.com/Reaparr/Reaparr/commit/84fb489ea2217844d57235665329f3ed460b2973))
* **WebAPI:** Add retry mechanism to poster image loading ensuring far less image time-outs ([3a80841](https://github.com/Reaparr/Reaparr/commit/3a80841351d47b5c00d3862238a7093b39ee1b0f))
* **WebAPI:** Add scripts and configurations for desktop builds on Linux, MacOS, and Windows ([3169fff](https://github.com/Reaparr/Reaparr/commit/3169fff04257dd84c4ca44a2a04b36ce3666c424))
* **Web-UI:** Add strikethrough through the Plex server name on the Downloads Table when there is no Plex account that has access ([570b861](https://github.com/Reaparr/Reaparr/commit/570b861881a9034b8decb3e4d6ac51fb11c9ae4e))
* **Web-UI:** Added a spinning animation next to Plex Servers that are currently syncing their Plex libaries ([36b8b1f](https://github.com/Reaparr/Reaparr/commit/36b8b1f20dd30cbc57d223ad513a028537337121))
* **Web-UI:** Added a update dialog when there is a new Reaparr release ([58da7db](https://github.com/Reaparr/Reaparr/commit/58da7dbbe6a3b9bab3bcaf6c1379fac594805b96))
* **WebAPI:** Added an override to mark a server as owned such that it will not be used in Sonarr/Radarr results. This prevents downloading your own media already in your possession ([dcbb909](https://github.com/Reaparr/Reaparr/commit/dcbb90960b82f4b9cb3ae5362f2308ad3db114b9))
* **WebAPI:** Added auto-recovery of DownloadTasks when Reaparr crashes and auto pause when downloading and Reaparr shutsdown ([b755760](https://github.com/Reaparr/Reaparr/commit/b7557606822d8c1b0d5827a1570d3f632def4385))
* **WebAPI:** Added fallback for Windows to lauch browser if the desktop window fails to render thanks to missing webview ([334a7d9](https://github.com/Reaparr/Reaparr/commit/334a7d9dfebaa556a7912177def691d1e01cff31))
* **Web-UI:** Added IsOwned and IsEnabled toggles on the Server Settings dialog ([dc70c58](https://github.com/Reaparr/Reaparr/commit/dc70c586e6c28476a03ce10f296c5f411ffa869a))
* **WebAPI:** Added option to add a GITHUB_TOKEN to Reaparr to circumvent the Github ratelimits ([15ca26a](https://github.com/Reaparr/Reaparr/commit/15ca26ae0f83b2106c61c10c87d4ac2e82e8430d))
* **WebAPI:** Added periodic auto PlexLibrary media sync, every hour Reaparr will check if there is an update to a PlexLibrary ans resync the media ([890ce26](https://github.com/Reaparr/Reaparr/commit/890ce26709fca806cae1c21643467ae0e2e14524))
* **Web-UI:** Added Plex server command button in the Server settings to delete a Plex Server ([baf277c](https://github.com/Reaparr/Reaparr/commit/baf277c3a6f8a3f29fbb0e12ec63d2c252af09ed))
* **WebAPI:** Added PlexLibrary access history tracking to determine and look back if access to a library has been lost or gained ([edfd374](https://github.com/Reaparr/Reaparr/commit/edfd374472449805e9e9ecb14e9da8fc58699380))
* **Web-UI:** Added progress to the download update pop-up ([931e110](https://github.com/Reaparr/Reaparr/commit/931e110bbc0583f87c2dca297d9d4ab9e36336e6))
* **WebAPI:** Added seperate build CLI project for the desktop build workflow ([2df35d6](https://github.com/Reaparr/Reaparr/commit/2df35d637a3d8c8465238e208a95de31f04e34dd))
* **Web-UI:** Added translations for the new AutoPaused and AutoMovePaused ([25fc94c](https://github.com/Reaparr/Reaparr/commit/25fc94c7af54f11fcf3518c541454500af9d0cd8))
* **Web-UI:** Auto scroll to the last scroll position when navigating from and to the media overview ([45afb8f](https://github.com/Reaparr/Reaparr/commit/45afb8f9e96c0800f8cb34241f7524be5dabfc3d))
* **WebAPI:** Auto-recovery for Downloadtasks that are downloading or moving media files to destination when Reaparr shuts down or crashes ([f436d1c](https://github.com/Reaparr/Reaparr/commit/f436d1cec86b32859bc3382dcb3ae1ed59a61adb))
* **Web-UI:** Enhance log viewer with selection and copy functionality ([ecd0c0d](https://github.com/Reaparr/Reaparr/commit/ecd0c0daddb19dfc3ecaabc771937f5e7640ad4e))
* **Web-UI:** Enhance log viewer with selection and copy functionality ([d26c577](https://github.com/Reaparr/Reaparr/commit/d26c577260ad5beea64415aa2c97b4f639c414d4))
* **Web-UI:** Filtering media in the MediaOverview will now only display options that will give results ([1fd0165](https://github.com/Reaparr/Reaparr/commit/1fd01654c8e51eac92533aa4f9dbf122e25f335f))
* **Web-UI:** First draft version of Plex library access history overview ([c7123ab](https://github.com/Reaparr/Reaparr/commit/c7123abed23253c6b95961ade7a1b654c8580a21))
* **WebAPI:** Implement app update download progress tracking ([aec0c6e](https://github.com/Reaparr/Reaparr/commit/aec0c6eb93b6dd3b5bca7c7eff7f2528cb30fae2))
* **WebAPI:** Implement desktop single-instance coordination and window lifecycle. This allows Reaparr to keep running in the background when the window closes on desktop ([fcbc34c](https://github.com/Reaparr/Reaparr/commit/fcbc34c1adccd969deff246356f1a082df6451b5))
* **WebAPI:** Implement GitHub releases fetching and mapping to showcase new updates ([a750151](https://github.com/Reaparr/Reaparr/commit/a750151a4923ef4a667304867de29b2090565839))
* **WebAPI:** Implement live log streaming via SignalR ([63a5492](https://github.com/Reaparr/Reaparr/commit/63a5492f9265208dccf0df4263d9de84e5fda11e))
* **Web-UI:** Implement live log viewer under Settings => Logs with realtime updates ([6bc494e](https://github.com/Reaparr/Reaparr/commit/6bc494e9e0b6f8f8dd13827ad7ff7d129b1bcef9))
* **WebAPI:** Implement update management endpoints for checking and applying updates ([0e32c45](https://github.com/Reaparr/Reaparr/commit/0e32c45673695c22162ecfe9d22adfb10e3c09fb))
* **WebAPI:** Implement update Reaparr check endpoint and related background job to keep checking every hour ([bb0ed40](https://github.com/Reaparr/Reaparr/commit/bb0ed409a3b286ecfcbb58b36ac94aa41c3cd76a))
* **WebAPI:** Implemented FlexQuery.NET as the new media filter and sorter ([e9c6da3](https://github.com/Reaparr/Reaparr/commit/e9c6da36a6601986c3aa71efe15cbed0bb128327))
* **Web-UI:** Reaparr now reloads a media overview with the last set filter and sort parameters ([ff55764](https://github.com/Reaparr/Reaparr/commit/ff55764bd5dda0dd86d37368c605f938e2afb64a))
* **Web-UI:** Removed the hide button in the Plex server settings, this is now meant to be hidden/disabled through the Server Configuration tab ([29166a8](https://github.com/Reaparr/Reaparr/commit/29166a8a07c745532465240ab52b2a6af625ed23))
* **Web-UI:** There is now a Library Access timeline visible under settings => Accounts => Scroll to bottom to view ([7728655](https://github.com/Reaparr/Reaparr/commit/7728655ba885ce6b82c2454dd9b077524df018f8))
* **Web-UI:** When clicking on a media flter menu item again, after it is checked, will now uncheck it ([c30b696](https://github.com/Reaparr/Reaparr/commit/c30b6969216272c2ca60f6d834fdd634c8a99380))


### Performance Improvements

* **WebAPI:** Added media overview cache for the home page to greatly improve loading times ([acfbbee](https://github.com/Reaparr/Reaparr/commit/acfbbee3a2078b5458e10a10071505da398ab821))
* **Web-UI:** Batch page fetches, reduce overscan, and prefetch before scroll ([c09faec](https://github.com/Reaparr/Reaparr/commit/c09faeca126234b3a8580e08de4417dc505e588f))
* **Web-UI:** Defer thumbnail loading to viewport-visible rows only ([c4d77b1](https://github.com/Reaparr/Reaparr/commit/c4d77b139ddcc941c05b75055543cf190ebc28b4))
* **Web-UI:** Fetch filter metadata via dedicated endpoint instead of page response ([e91086c](https://github.com/Reaparr/Reaparr/commit/e91086ca1baa926141da1d723c079c828d2c5417))
* **Web-UI:** Implement paginated loading for media poster pages, this should make first-load much faster ([cacdfc5](https://github.com/Reaparr/Reaparr/commit/cacdfc53abc8e548ae79865bfda1c4010f83f8af))
* **Web-UI:** Made some medium performance improvement on the poster media table to speed up rendering ([abc9ecf](https://github.com/Reaparr/Reaparr/commit/abc9ecf74a7d584c277ece071057cc0fa63a5a19))
* **Web-UI:** Made some performance improvement Mediaposter to use less nested components to speed up rendering ([f6c3896](https://github.com/Reaparr/Reaparr/commit/f6c38969f65e71b2663730ad20deb0048f68e342))
* **WebAPI:** Move media sorting calculations to back-end to increase performance in the the front-end ([b1905f8](https://github.com/Reaparr/Reaparr/commit/b1905f835bb1de436da3cdcd54840c18df240ed0))
* **Web-UI:** Optimize poster table render and scroll performance ([e0ff569](https://github.com/Reaparr/Reaparr/commit/e0ff569d11e68f68c21fcd1fb79aeda346c27365))
* **Web-UI:** Preload thumbnails for overscan rows with wider buffer ([691eafb](https://github.com/Reaparr/Reaparr/commit/691eafbf2f9408c66dc5244a62a1370d6265e0ab))
* **WebAPI:** Strip filter metadata from media page responses and serve lazily ([9ff0807](https://github.com/Reaparr/Reaparr/commit/9ff0807d48352c822de26e579057e9a4e87b41f5))


### Reverts

* **Web-UI:** Revert "improvements" ([cb481da](https://github.com/Reaparr/Reaparr/commit/cb481da31a34e222af0c69daf0fedb742b7b282f))
* **Web-UI:** Revert "improvements" ([359583a](https://github.com/Reaparr/Reaparr/commit/359583a165710fc0bfdfbe55729fac743e5202e5))
* **WebAPI:** Revert migration ([b1cb378](https://github.com/Reaparr/Reaparr/commit/b1cb378cbe5d93c77be1a438878c4225ace7f1d2))
* **WebAPI:** Revert migraton ([59d5d1f](https://github.com/Reaparr/Reaparr/commit/59d5d1faf6fae1a3d3e6713d83303bfc60c55daf))
* **WebAPI:** Revert ([f38289b](https://github.com/Reaparr/Reaparr/commit/f38289bcba167b20170fa7fe3f853364a634d5d9))

# [0.38.0-dev.22](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.21...v0.38.0-dev.22) (2026-07-10)


### Bug Fixes

* **WebAPI:** Disable paging for zero page size ([691524e](https://github.com/Reaparr/Reaparr/commit/691524ef58ad92e0622f617f78e9fb05d14ef7ff))


### Features

* **Web-UI:** Add loading indicators for filter menu and alphabet navigation ([84fb489](https://github.com/Reaparr/Reaparr/commit/84fb489ea2217844d57235665329f3ed460b2973))


### Performance Improvements

* **WebAPI:** Added media overview cache for the home page to greatly improve loading times ([acfbbee](https://github.com/Reaparr/Reaparr/commit/acfbbee3a2078b5458e10a10071505da398ab821))
* **Web-UI:** Batch page fetches, reduce overscan, and prefetch before scroll ([c09faec](https://github.com/Reaparr/Reaparr/commit/c09faeca126234b3a8580e08de4417dc505e588f))
* **Web-UI:** Defer thumbnail loading to viewport-visible rows only ([c4d77b1](https://github.com/Reaparr/Reaparr/commit/c4d77b139ddcc941c05b75055543cf190ebc28b4))
* **Web-UI:** Fetch filter metadata via dedicated endpoint instead of page response ([e91086c](https://github.com/Reaparr/Reaparr/commit/e91086ca1baa926141da1d723c079c828d2c5417))
* **Web-UI:** Optimize poster table render and scroll performance ([e0ff569](https://github.com/Reaparr/Reaparr/commit/e0ff569d11e68f68c21fcd1fb79aeda346c27365))
* **Web-UI:** Preload thumbnails for overscan rows with wider buffer ([691eafb](https://github.com/Reaparr/Reaparr/commit/691eafbf2f9408c66dc5244a62a1370d6265e0ab))
* **WebAPI:** Strip filter metadata from media page responses and serve lazily ([9ff0807](https://github.com/Reaparr/Reaparr/commit/9ff0807d48352c822de26e579057e9a4e87b41f5))

# [0.38.0-dev.21](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.20...v0.38.0-dev.21) (2026-06-07)


### Bug Fixes

* **WebAPI:** Allow download folder media type none ([5bb25b9](https://github.com/Reaparr/Reaparr/commit/5bb25b9d1a8d993170804bb3847a158a64b092b6))
* **WebAPI:** Correct all-library alphabet navigation order ([396eea4](https://github.com/Reaparr/Reaparr/commit/396eea4d92627786f3be398ea4f38b79ab9ecf16))
* **Web-UI:** Distinguish between disabled and inaccessible servers ([2039230](https://github.com/Reaparr/Reaparr/commit/20392309764672dcf3f944384366f05979465967))
* **WebAPI:** Fix incorrect job status updates due to missing listeners ([344d642](https://github.com/Reaparr/Reaparr/commit/344d6425be7aee83baaf8c65ada6e28f18dda5e8))
* **WebAPI:** Fixed an issue where inaccessible servers would still show up on the home page, this media is now always filtered out ([b4d08a6](https://github.com/Reaparr/Reaparr/commit/b4d08a6f96ee747e269dd466a0ca3f2aac52e91b))
* **WebAPI:** Fixed PlexLibrary not being sent after a RefreshLibraryMedia ([cb323bc](https://github.com/Reaparr/Reaparr/commit/cb323bcea6091d1d76d3154d0397d4ee80176663))
* **Web-UI:** Fixed the alphabetical order of the Plex libraries in the server drawer, now its movies, then tv-shows then the rest ([e344b0e](https://github.com/Reaparr/Reaparr/commit/e344b0e2f1b95a756925b39351a3ffcd15c8ee36))
* **Web-UI:** Handle empty job update payloads ([5d89ba8](https://github.com/Reaparr/Reaparr/commit/5d89ba8201631dcbcb38b49a18a3b8bb5b896388))
* **frontend:** mark inaccessible media header names ([4feeb97](https://github.com/Reaparr/Reaparr/commit/4feeb97b06d84710e9817a05d4eb681955d69b33))
* **WebAPI:** Preserve Plex library metrics during refresh ([6771d1c](https://github.com/Reaparr/Reaparr/commit/6771d1c57e500b200958bab92f6254efc2385a5a))
* **WebAPI:** Remove Database.EnsureCreated() from DbContext constructor, this was causing errors during unit tests ([26e7d12](https://github.com/Reaparr/Reaparr/commit/26e7d12ae2cf0023e40fe375081ab394ec0597f7))
* **Web-UI:** Show server name on fallback posters ([5490890](https://github.com/Reaparr/Reaparr/commit/549089046ab94c08875a3b9c8d61e6a1dee0ed14))
* **WebAPI:** Validate setup folder paths by existence ([5314d95](https://github.com/Reaparr/Reaparr/commit/5314d952eced13b8f685ae49283fcaef283f7449)), closes [#599](https://github.com/Reaparr/Reaparr/issues/599)


### Features

* **Web-UI:** Add strikethrough through the Plex server name on the Downloads Table when there is no Plex account that has access ([570b861](https://github.com/Reaparr/Reaparr/commit/570b861881a9034b8decb3e4d6ac51fb11c9ae4e))
* **Web-UI:** Added Plex server command button in the Server settings to delete a Plex Server ([baf277c](https://github.com/Reaparr/Reaparr/commit/baf277c3a6f8a3f29fbb0e12ec63d2c252af09ed))

# [0.38.0-dev.20](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.19...v0.38.0-dev.20) (2026-05-24)


### Bug Fixes

* **WebAPI:** Disable downloader disk precheck ([d8b0290](https://github.com/Reaparr/Reaparr/commit/d8b0290e9c5b99e8f7cfce4e63138ab58df06164))
* **WebAPI:** Fix integration test download flow ([1994ace](https://github.com/Reaparr/Reaparr/commit/1994acef27940ee6eedfe22ef451e12818612163))
* **WebAPI:** Persist verified download size ([166125a](https://github.com/Reaparr/Reaparr/commit/166125a8b8165c0226ba65f75b45d0c7013e4ad7))
* **WebAPI:** Reconcile missing direct download completion callback ([e344560](https://github.com/Reaparr/Reaparr/commit/e344560e4df7e4408ac96f43d1dc4e708078daf1))
* **WebAPI:** Refresh desktop ready state per window ([f9d526c](https://github.com/Reaparr/Reaparr/commit/f9d526c8f419f763927464ae2b8023ac453bf13c))
* **WebAPI:** Verify completed downloads before finishing ([#596](https://github.com/Reaparr/Reaparr/issues/596)) ([be20b8f](https://github.com/Reaparr/Reaparr/commit/be20b8f899f52fb1a166ce768bb1e1fb5e767c01))
* **WebAPI:** Verify completed downloads before finishing ([b1a72e2](https://github.com/Reaparr/Reaparr/commit/b1a72e24ca058b02e40bca3ab4b19e7bfb52c372))


### Features

* **WebAPI:** Added fallback for Windows to lauch browser if the desktop window fails to render thanks to missing webview ([334a7d9](https://github.com/Reaparr/Reaparr/commit/334a7d9dfebaa556a7912177def691d1e01cff31))

# [0.38.0-dev.19](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.18...v0.38.0-dev.19) (2026-05-23)


### Bug Fixes

* **WebAPI:** Add DownloadQueue retry cooldown ([fae413d](https://github.com/Reaparr/Reaparr/commit/fae413d8e1e45f3c904c653bd5a1f0c0a3349d24))
* **WebAPI:** Add retry cooldown and boot-time queue kick to DownloadQueue ([#586](https://github.com/Reaparr/Reaparr/issues/586)) ([5c412ee](https://github.com/Reaparr/Reaparr/commit/5c412eed2088129201a9c5078dfdf44e1d1dca2f))
* **WebAPI:** Add retry cooldown and boot-time queue kick to DownloadQueue ([8fd13ac](https://github.com/Reaparr/Reaparr/commit/8fd13acb6974e11a12eccba910e3f88fafacde9a))
* **WebAPI:** Add retry cooldown and boot-time queue kick to DownloadQueue ([3050f52](https://github.com/Reaparr/Reaparr/commit/3050f52093d26c6b42b5b7d686c1fdeabbc23c57))
* **WebAPI:** Backfill granted history events ([e767540](https://github.com/Reaparr/Reaparr/commit/e76754098a5be52ae8adece1458ba3055b372314))
* **WebAPI:** Fixed the contentChangedAt being seconds since library createdAt and not a unix since epoch ([19f46c2](https://github.com/Reaparr/Reaparr/commit/19f46c24940aa9819a11f8183eb5f981b61921c5))
* **WebAPI:** Normalize SQLite DateTime values to UTC ([ac87642](https://github.com/Reaparr/Reaparr/commit/ac87642271170d22c18eff9fd51b0b37b4f7373e))
* **WebAPI:** Recover zombie Downloading tasks left over from a crash ([#585](https://github.com/Reaparr/Reaparr/issues/585)) ([650d2aa](https://github.com/Reaparr/Reaparr/commit/650d2aa40c4b0f4c07812fceccd41dc730cb6c62))
* **WebAPI:** Recover zombie Downloading tasks left over from a crash ([35187f1](https://github.com/Reaparr/Reaparr/commit/35187f125523845c850368c5a648cbc991623869))
* **WebAPI:** Skip boot queue kick in integration tests ([57ffea1](https://github.com/Reaparr/Reaparr/commit/57ffea16e8ed22335e18feb9715c593f23b31a3c))
* **WebAPI:** Stabilize DownloadQueue restart integration test ([9c0d78d](https://github.com/Reaparr/Reaparr/commit/9c0d78dfcd4eb1b3eab9ce75b88f6d931099f361))


### Features

* **Web-UI:** Added a spinning animation next to Plex Servers that are currently syncing their Plex libaries ([36b8b1f](https://github.com/Reaparr/Reaparr/commit/36b8b1f20dd30cbc57d223ad513a028537337121))
* **WebAPI:** Added auto-recovery of DownloadTasks when Reaparr crashes and auto pause when downloading and Reaparr shutsdown ([b755760](https://github.com/Reaparr/Reaparr/commit/b7557606822d8c1b0d5827a1570d3f632def4385))
* **WebAPI:** Added periodic auto PlexLibrary media sync, every hour Reaparr will check if there is an update to a PlexLibrary ans resync the media ([890ce26](https://github.com/Reaparr/Reaparr/commit/890ce26709fca806cae1c21643467ae0e2e14524))
* **WebAPI:** Added PlexLibrary access history tracking to determine and look back if access to a library has been lost or gained ([edfd374](https://github.com/Reaparr/Reaparr/commit/edfd374472449805e9e9ecb14e9da8fc58699380))
* **Web-UI:** Added translations for the new AutoPaused and AutoMovePaused ([25fc94c](https://github.com/Reaparr/Reaparr/commit/25fc94c7af54f11fcf3518c541454500af9d0cd8))
* **WebAPI:** Auto-recovery for Downloadtasks that are downloading or moving media files to destination when Reaparr shuts down or crashes ([f436d1c](https://github.com/Reaparr/Reaparr/commit/f436d1cec86b32859bc3382dcb3ae1ed59a61adb))
* **Web-UI:** First draft version of Plex library access history overview ([c7123ab](https://github.com/Reaparr/Reaparr/commit/c7123abed23253c6b95961ade7a1b654c8580a21))
* **Web-UI:** There is now a Library Access timeline visible under settings => Accounts => Scroll to bottom to view ([7728655](https://github.com/Reaparr/Reaparr/commit/7728655ba885ce6b82c2454dd9b077524df018f8))


### Reverts

* **WebAPI:** Revert migration ([b1cb378](https://github.com/Reaparr/Reaparr/commit/b1cb378cbe5d93c77be1a438878c4225ace7f1d2))
* **WebAPI:** Revert migraton ([59d5d1f](https://github.com/Reaparr/Reaparr/commit/59d5d1faf6fae1a3d3e6713d83303bfc60c55daf))

# [0.38.0-dev.18](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.17...v0.38.0-dev.18) (2026-05-17)


### Bug Fixes

* **WebAPI:** Auto-retry downloads after ServerUnreachable, Error, DownloadClientError ([#584](https://github.com/Reaparr/Reaparr/issues/584)) ([957ef85](https://github.com/Reaparr/Reaparr/commit/957ef8519fd1a26aebf5cfae3410017da63f9413))
* **WebAPI:** Auto-retry downloads after ServerUnreachable, Error, DownloadClientError ([de67420](https://github.com/Reaparr/Reaparr/commit/de67420dd22ae78d709903e37f5b0dfde8f86e06))
* **WebAPI:** Escape search query values that might mess up the search ([2757865](https://github.com/Reaparr/Reaparr/commit/27578653e9230aa1b6d3ea6ba0e0ed2a78bfbfbe))
* **WebAPI:** Fixed some sorting in the media overview to be doubly sorted leading to inconsisten sorting ([ce8475b](https://github.com/Reaparr/Reaparr/commit/ce8475bb6f330b459dbd40fed07dbbe5299285ee))
* **Web-UI:** Fixed the sorting on MediaTable view ([70fb472](https://github.com/Reaparr/Reaparr/commit/70fb472697d1e7bbfa5ba2b762992bf7bd6139fa))
* **WebAPI:** Handle HTTP retry exceptions ([e797641](https://github.com/Reaparr/Reaparr/commit/e797641b09aa7c4e9ff8c3d24807caa5da55da91))
* **WebAPI:** Handle zero media size fallback ([3f1dee5](https://github.com/Reaparr/Reaparr/commit/3f1dee59cc6b1a036626be5e004d44a3d94f4533))
* **data:** rehydrate persisted tv show IDs before season/episode inserts ([da4e1ac](https://github.com/Reaparr/Reaparr/commit/da4e1acae9190d73898ee2063dc2f910414415a1))
* **Web-UI:** Remove index column from mediaoverview table, its obsolete ([c2d0a52](https://github.com/Reaparr/Reaparr/commit/c2d0a523d6facec7bba9137240b06e5a1b88d4de))
* **Web-UI:** Shortend the debounce time from searching from 3 to 1 seconds to make it more reactive ([df3010e](https://github.com/Reaparr/Reaparr/commit/df3010e64b69cb38140bae9e71464964655c13e5))
* **WebAPI:** When restarting a DownloadTask, it will refetch the latest media source data ([2befea1](https://github.com/Reaparr/Reaparr/commit/2befea10b949cbeaddc25dc96248f1266e896612))


### Features

* **WebAPI:** Add retry mechanism to poster image loading ensuring far less image time-outs ([3a80841](https://github.com/Reaparr/Reaparr/commit/3a80841351d47b5c00d3862238a7093b39ee1b0f))
* **Web-UI:** Auto scroll to the last scroll position when navigating from and to the media overview ([45afb8f](https://github.com/Reaparr/Reaparr/commit/45afb8f9e96c0800f8cb34241f7524be5dabfc3d))
* **Web-UI:** Filtering media in the MediaOverview will now only display options that will give results ([1fd0165](https://github.com/Reaparr/Reaparr/commit/1fd01654c8e51eac92533aa4f9dbf122e25f335f))
* **WebAPI:** Implemented FlexQuery.NET as the new media filter and sorter ([e9c6da3](https://github.com/Reaparr/Reaparr/commit/e9c6da36a6601986c3aa71efe15cbed0bb128327))
* **Web-UI:** Reaparr now reloads a media overview with the last set filter and sort parameters ([ff55764](https://github.com/Reaparr/Reaparr/commit/ff55764bd5dda0dd86d37368c605f938e2afb64a))
* **Web-UI:** When clicking on a media flter menu item again, after it is checked, will now uncheck it ([c30b696](https://github.com/Reaparr/Reaparr/commit/c30b6969216272c2ca60f6d834fdd634c8a99380))


### Performance Improvements

* **Web-UI:** Implement paginated loading for media poster pages, this should make first-load much faster ([cacdfc5](https://github.com/Reaparr/Reaparr/commit/cacdfc53abc8e548ae79865bfda1c4010f83f8af))
* **Web-UI:** Made some medium performance improvement on the poster media table to speed up rendering ([abc9ecf](https://github.com/Reaparr/Reaparr/commit/abc9ecf74a7d584c277ece071057cc0fa63a5a19))
* **Web-UI:** Made some performance improvement Mediaposter to use less nested components to speed up rendering ([f6c3896](https://github.com/Reaparr/Reaparr/commit/f6c38969f65e71b2663730ad20deb0048f68e342))
* **WebAPI:** Move media sorting calculations to back-end to increase performance in the the front-end ([b1905f8](https://github.com/Reaparr/Reaparr/commit/b1905f835bb1de436da3cdcd54840c18df240ed0))


### Reverts

* **WebAPI:** Revert ([f38289b](https://github.com/Reaparr/Reaparr/commit/f38289bcba167b20170fa7fe3f853364a634d5d9))

# [0.38.0-dev.17](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.16...v0.38.0-dev.17) (2026-05-07)


### Bug Fixes

* **WebAPI:** Add donation link to the docker logging at the top ([b116b23](https://github.com/Reaparr/Reaparr/commit/b116b23f5c205445cba891443af6f67f8dbe98de))
* **Web-UI:** Correct docker runtime config platform and version baking ([360db11](https://github.com/Reaparr/Reaparr/commit/360db117fbd9a4210d30fb74cf4834735f7fa73e))
* **WebAPI:** enforce init-adduser before reaparr service startup ([7de81cb](https://github.com/Reaparr/Reaparr/commit/7de81cb392c14e2ef1a31f0ef7ed187eacced5b0))
* **WebAPI:** Finally fixed a several year old problem where Reaparr would crash the first time and then work afterwards! It now starts up much faster the first time ([f58e989](https://github.com/Reaparr/Reaparr/commit/f58e9891212337082a0669a504f693c0cf3e7e43))

# [0.38.0-dev.16](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.15...v0.38.0-dev.16) (2026-05-06)


### Bug Fixes

* **docker:** use PUID/PGID ownership for /Config ([#579](https://github.com/Reaparr/Reaparr/issues/579)) ([f5b80ac](https://github.com/Reaparr/Reaparr/commit/f5b80acc0e53337a84b7257a2d7e535660e3ebd4))
* **docker:** use PUID/PGID ownership for /Config ([87b5308](https://github.com/Reaparr/Reaparr/commit/87b53089afa224a6a2f48a630b08717dfa73912b))

# [0.38.0-dev.15](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.14...v0.38.0-dev.15) (2026-05-06)


### Bug Fixes

* **WebAPI:** Fix Docker /Config ownership bootstrap for [#578](https://github.com/Reaparr/Reaparr/issues/578) ([6e491a2](https://github.com/Reaparr/Reaparr/commit/6e491a227d283c92c697c1f4eae91b5600a67e3e))
* **WebAPI:** Fix missing log text in tests ([a5e18e1](https://github.com/Reaparr/Reaparr/commit/a5e18e174e69dc201d63a88bb37f15a7365887ef))
* **WebAPI:** Fixed the missing new line between logging ([1ffd5ef](https://github.com/Reaparr/Reaparr/commit/1ffd5efdee7eb885b68d35fa6f542d5cb1a194a1))
* **WebAPI:** Handle disabled server updates ([c91c8ee](https://github.com/Reaparr/Reaparr/commit/c91c8ee767b78df0957f4b187487774fdc81bfde))
* **WebAPI:** Queue inspect jobs with resilient disabled-server filtering ([79b769b](https://github.com/Reaparr/Reaparr/commit/79b769b68b85300f5343a5729af55478d80e7016))
* **Web-UI:** Redirect to login only on unauthorized ([2d2b52e](https://github.com/Reaparr/Reaparr/commit/2d2b52eccae7399a380a4a87572092d64f74721f))
* **WebAPI:** Return conflict for disabled server ([184e962](https://github.com/Reaparr/Reaparr/commit/184e96219d07185bb528ae3c5eb525b379f3c567))
* **WebAPI:** Stabilize PublicApi torrent tests and clean test logging ([95516fc](https://github.com/Reaparr/Reaparr/commit/95516fc2dac0df357cb54fb07e968d60c55d2194))
* **Web-UI:** Stop background render loop when animation is disabled ([b521a56](https://github.com/Reaparr/Reaparr/commit/b521a566e26b99f0429622b7bd933bcee98d68ff)), closes [#573](https://github.com/Reaparr/Reaparr/issues/573)


### Features

* **WebAPI:** Added an override to mark a server as owned such that it will not be used in Sonarr/Radarr results. This prevents downloading your own media already in your possession ([dcbb909](https://github.com/Reaparr/Reaparr/commit/dcbb90960b82f4b9cb3ae5362f2308ad3db114b9))
* **Web-UI:** Added IsOwned and IsEnabled toggles on the Server Settings dialog ([dc70c58](https://github.com/Reaparr/Reaparr/commit/dc70c586e6c28476a03ce10f296c5f411ffa869a))
* **Web-UI:** Removed the hide button in the Plex server settings, this is now meant to be hidden/disabled through the Server Configuration tab ([29166a8](https://github.com/Reaparr/Reaparr/commit/29166a8a07c745532465240ab52b2a6af625ed23))

# [0.38.0-dev.14](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.13...v0.38.0-dev.14) (2026-05-03)


### Bug Fixes

* **WebAPI:** Ensure Reaparr closes fully when applying the update ([2869197](https://github.com/Reaparr/Reaparr/commit/2869197a9de7f38c9b38df4941f079317990f1f2))
* **WebAPI:** Fix a startup issue on Windows desktop where background jobs were not found ([69ee826](https://github.com/Reaparr/Reaparr/commit/69ee8262b60c077633e40e4e90d8bc9e42da6ae7))
* **WebAPI:** Fix Build unit test dependency wiring ([f0a2da0](https://github.com/Reaparr/Reaparr/commit/f0a2da068bde95bceab87eff1ba5e0b46a28a7b1))
* **build:** harden desktop packaging filesystem paths ([46dc9bc](https://github.com/Reaparr/Reaparr/commit/46dc9bcda8d62ee3de4fadff07a478da0590990f))


### Features

* **WebAPI:** Add error dialog on startup if Reaparr in desktop mode fails ([9e82a78](https://github.com/Reaparr/Reaparr/commit/9e82a785ebb596f31339df794d324f1ecf1e1e95))
* **WebAPI:** Add error pop-up dialog when Reaparr fails to start in desktop mode ([d7baf59](https://github.com/Reaparr/Reaparr/commit/d7baf59b8f40ddab0e3da9603ebc21d3c0bd5121))

# [0.38.0-dev.13](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.12...v0.38.0-dev.13) (2026-05-01)


### Bug Fixes

* **WebAPI:** Fix the Reaparr app not exiting on applying update ([e90ba14](https://github.com/Reaparr/Reaparr/commit/e90ba1424071f3220e7b029caaa60160e9927a1c))

# [0.38.0-dev.12](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.11...v0.38.0-dev.12) (2026-04-27)

# [0.38.0-dev.11](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.10...v0.38.0-dev.11) (2026-04-27)


### Bug Fixes

* **WebAPI:** Ensure per-runtime release channels and frontend depende… ([#572](https://github.com/Reaparr/Reaparr/issues/572)) ([7b01438](https://github.com/Reaparr/Reaparr/commit/7b014386a6139166cbb473f768efe861cb59a4b0))
* **WebAPI:** Ensure per-runtime release channels and frontend dependency install ([7db5301](https://github.com/Reaparr/Reaparr/commit/7db5301553f6ee3c6b525436d53286a47360a23c))
* **WebAPI:** Fix Dockerfile stage parsing ([6ae517e](https://github.com/Reaparr/Reaparr/commit/6ae517ebbbd206b02f49d84c653fc44c0e0cd893))
* **WebAPI:** Handle malformed release tags and improve update check fallback ([1da7d05](https://github.com/Reaparr/Reaparr/commit/1da7d05a4e7de003987a4fba27d120ba78ef56dd))


### Features

* **Web-UI:** Added progress to the download update pop-up ([931e110](https://github.com/Reaparr/Reaparr/commit/931e110bbc0583f87c2dca297d9d4ab9e36336e6))

# [0.38.0-dev.10](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.9...v0.38.0-dev.10) (2026-04-24)


### Bug Fixes

* **WebAPI:** Use per-rid release channels for desktop uploads ([3b3122b](https://github.com/Reaparr/Reaparr/commit/3b3122b8386d9f7ef1693947e3ee3341858738ee))

# [0.38.0-dev.9](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.8...v0.38.0-dev.9) (2026-04-24)


### Bug Fixes

* **WebAPI:** Patch vulnerable ASP.NET Core packages ([f5aad38](https://github.com/Reaparr/Reaparr/commit/f5aad380886fa0d9808e1ba56d1ed5a20226bdf4))
* **WebAPI:** Serialize desktop release uploads ([197d51e](https://github.com/Reaparr/Reaparr/commit/197d51e3f335e2038a4936bbc3fe48d516964903))

# [0.38.0-dev.10](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.9...v0.38.0-dev.10) (2026-04-24)


### Bug Fixes

* **WebAPI:** Patch vulnerable ASP.NET Core packages ([f5aad38](https://github.com/Reaparr/Reaparr/commit/f5aad380886fa0d9808e1ba56d1ed5a20226bdf4))

# [0.38.0-dev.9](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.8...v0.38.0-dev.9) (2026-04-23)


### Bug Fixes

* **WebAPI:** Serialize desktop release uploads ([197d51e](https://github.com/Reaparr/Reaparr/commit/197d51e3f335e2038a4936bbc3fe48d516964903))

# [0.38.0-dev.8](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.7...v0.38.0-dev.8) (2026-04-23)


### Bug Fixes

* **WebAPI:** Correct desktop packaging executable names ([9816443](https://github.com/Reaparr/Reaparr/commit/981644382c269370e8bf5b13db28d1ce602bf340))
* **WebAPI:** Ensure desktop window is disposed and re-created after closing to background ([ed3e198](https://github.com/Reaparr/Reaparr/commit/ed3e198f085224d58513ff62c0492b2bc4cda684))
* **WebAPI:** Fixed an issue where the default FolderPaths could not be updated ([23030a9](https://github.com/Reaparr/Reaparr/commit/23030a9fe258c753560dacf8cd0911b776934f40))
* **WebAPI:** Fixed external links not opening the browser when running Reaparr in Desktop mode ([5fce646](https://github.com/Reaparr/Reaparr/commit/5fce646a1f7b961d2c94e37a3646bd63608f83f2))
* **Web-UI:** Fixed some setup page translations not updating when the language is changes ([a7a8b37](https://github.com/Reaparr/Reaparr/commit/a7a8b37a6872f7ce69a949826686d3719123b557))
* **WebAPI:** Log failures when notifying Radarr and Sonarr on startup ([5ad58e7](https://github.com/Reaparr/Reaparr/commit/5ad58e735558400526b283d1de446207de05723f))
* **Web-UI:** Set app version and platform when not logged in yet ([fb11391](https://github.com/Reaparr/Reaparr/commit/fb1139164029b7b710e193ccf62f447050de23ae))
* **WebAPI:** Skip update check if Velopack is not installed in desktop mode ([50cdca1](https://github.com/Reaparr/Reaparr/commit/50cdca11fc58189084d7f1f0bbb42d8979e51278))


### Features

* **WebAPI:** Added seperate build CLI project for the desktop build workflow ([2df35d6](https://github.com/Reaparr/Reaparr/commit/2df35d637a3d8c8465238e208a95de31f04e34dd))

# [0.38.0-dev.7](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.6...v0.38.0-dev.7) (2026-04-22)


### Bug Fixes

* **WebAPI:** Fixed an issue where the logging to log files contained a lot of noise making it unreadable ([8add639](https://github.com/Reaparr/Reaparr/commit/8add639722cdb087cdbebd431f0a82449b8baac1))
* **WebAPI:** Fixed new database creation failing due to incorrect seed data ([4365743](https://github.com/Reaparr/Reaparr/commit/43657439f3e2b6657caa83f882ee65b5dc30d7fe))


### Features

* **Web-UI:** Add app update download progress tracking in the update dialog ([c478334](https://github.com/Reaparr/Reaparr/commit/c478334d3c32c6e76abd10755c806b63abaf04ed))
* **WebAPI:** Add development middleware to disable authentication through environment variable I_AM_DUMB_SO_DISABLE_AUTHENTICATION ([990aa33](https://github.com/Reaparr/Reaparr/commit/990aa335565e65c3659ef553cc23aad631794348))
* **Web-UI:** Added a update dialog when there is a new Reaparr release ([58da7db](https://github.com/Reaparr/Reaparr/commit/58da7dbbe6a3b9bab3bcaf6c1379fac594805b96))
* **WebAPI:** Added option to add a GITHUB_TOKEN to Reaparr to circumvent the Github ratelimits ([15ca26a](https://github.com/Reaparr/Reaparr/commit/15ca26ae0f83b2106c61c10c87d4ac2e82e8430d))
* **Web-UI:** Enhance log viewer with selection and copy functionality ([ecd0c0d](https://github.com/Reaparr/Reaparr/commit/ecd0c0daddb19dfc3ecaabc771937f5e7640ad4e))
* **Web-UI:** Enhance log viewer with selection and copy functionality ([d26c577](https://github.com/Reaparr/Reaparr/commit/d26c577260ad5beea64415aa2c97b4f639c414d4))
* **WebAPI:** Implement app update download progress tracking ([aec0c6e](https://github.com/Reaparr/Reaparr/commit/aec0c6eb93b6dd3b5bca7c7eff7f2528cb30fae2))
* **WebAPI:** Implement desktop single-instance coordination and window lifecycle. This allows Reaparr to keep running in the background when the window closes on desktop ([fcbc34c](https://github.com/Reaparr/Reaparr/commit/fcbc34c1adccd969deff246356f1a082df6451b5))
* **WebAPI:** Implement GitHub releases fetching and mapping to showcase new updates ([a750151](https://github.com/Reaparr/Reaparr/commit/a750151a4923ef4a667304867de29b2090565839))
* **WebAPI:** Implement live log streaming via SignalR ([63a5492](https://github.com/Reaparr/Reaparr/commit/63a5492f9265208dccf0df4263d9de84e5fda11e))
* **Web-UI:** Implement live log viewer under Settings => Logs with realtime updates ([6bc494e](https://github.com/Reaparr/Reaparr/commit/6bc494e9e0b6f8f8dd13827ad7ff7d129b1bcef9))
* **WebAPI:** Implement update management endpoints for checking and applying updates ([0e32c45](https://github.com/Reaparr/Reaparr/commit/0e32c45673695c22162ecfe9d22adfb10e3c09fb))
* **WebAPI:** Implement update Reaparr check endpoint and related background job to keep checking every hour ([bb0ed40](https://github.com/Reaparr/Reaparr/commit/bb0ed409a3b286ecfcbb58b36ac94aa41c3cd76a))

# [0.38.0-dev.6](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.5...v0.38.0-dev.6) (2026-04-10)


### Bug Fixes

* **WebAPI:** Use per-architecture vpk channels to prevent release asset collisions ([a072f88](https://github.com/Reaparr/Reaparr/commit/a072f883d4b7f6d6ba703cf05b91cee6b4ad8ddb))

# [0.38.0-dev.5](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.4...v0.38.0-dev.5) (2026-04-10)


### Bug Fixes

* **WebAPI:** Add --channel flag to vpk upload steps to prevent OS auto-detection ([7278c40](https://github.com/Reaparr/Reaparr/commit/7278c40c0c8c369c619b0881afdfadf39fa44a24))

# [0.38.0-dev.4](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.3...v0.38.0-dev.4) (2026-04-10)


### Bug Fixes

* **WebAPI:** Serialize desktop uploads via dedicated job to prevent asset conflicts ([5d8493e](https://github.com/Reaparr/Reaparr/commit/5d8493e8b5b75db30b76c84ee3b8eb47db9ed264))

# [0.38.0-dev.3](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.2...v0.38.0-dev.3) (2026-04-10)


### Bug Fixes

* **WebAPI:** Add merge option to GitHub upload commands ([c17dbf0](https://github.com/Reaparr/Reaparr/commit/c17dbf02047d7773740e373abd6af864a03b5978))

# [0.38.0-dev.2](https://github.com/Reaparr/Reaparr/compare/v0.38.0-dev.1...v0.38.0-dev.2) (2026-04-10)


### Bug Fixes

* **WebAPI:** Update Node.js version and improve CI workflow configurations ([285de8f](https://github.com/Reaparr/Reaparr/commit/285de8f5ff237884917a2eca9ea74b1b5211cf0c))
* **WebAPI:** Update notification messages and Node.js version in release pipeline ([9ff413d](https://github.com/Reaparr/Reaparr/commit/9ff413d2a3b224c13b53e463795a86e08fce191f))

# [0.38.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.37.0...v0.38.0-dev.1) (2026-04-09)


### Bug Fixes

* **Web-UI:** Enforce auth status and logout consistency ([8020869](https://github.com/Reaparr/Reaparr/commit/802086997e5fbea4029e50928c3f27d4fd6ea446))
* **Web-UI:** Guard failed Plex account mutations ([e3bb89a](https://github.com/Reaparr/Reaparr/commit/e3bb89a6aa47f16148b12cd7260e5ec902022bd0))
* **Web-UI:** Guard failed server connection refreshes ([326d56f](https://github.com/Reaparr/Reaparr/commit/326d56f43a145e8c91691a636c362137e2cc4187))
* **Web-UI:** Harden locale selection and i18n guards ([e29e72f](https://github.com/Reaparr/Reaparr/commit/e29e72fb5492b7b5b225f44dffa900cb8934be23))
* **WebAPI:** Harden move download cancellation and job queueing ([efd281f](https://github.com/Reaparr/Reaparr/commit/efd281fd07403fc1ea6254d7019e3d2fcaa7a04c))
* **Web-UI:** Preserve download command failure state ([b42d3cb](https://github.com/Reaparr/Reaparr/commit/b42d3cb112247a059d1ec854103ec3de7e0a7d22))
* **Web-UI:** Refresh servers only after successful updates ([faffdd6](https://github.com/Reaparr/Reaparr/commit/faffdd63a52d060f222c671e063db342c7e9d777))
* **Web-UI:** Reset integration loading state on errors ([d7f615c](https://github.com/Reaparr/Reaparr/commit/d7f615c2fc8c721c57f7adcbcca519a3c3f2a3ac))
* **WebAPI:** Respect client-owned download failure statuses ([ccf8c42](https://github.com/Reaparr/Reaparr/commit/ccf8c42a89a0e91aab97fd5ed00d9dcd6328fa86))
* **Web-UI:** Stabilize account dialog validation and save flows ([6d0d4a6](https://github.com/Reaparr/Reaparr/commit/6d0d4a6b35eb0fb9cdfd7c02a067686f3d02e910))
* **Web-UI:** Stabilize settings autosave subscriptions ([e7c4a5c](https://github.com/Reaparr/Reaparr/commit/e7c4a5c057f5620d5cfa7d7dd34a8e012a83cd44))
* **Web-UI:** Surface invalid Plex credentials in account dialog ([5067b2c](https://github.com/Reaparr/Reaparr/commit/5067b2cb77fd20f754e9d817bad14e085b4b0ed9))


### Features

* **WebAPI:** Add desktop build workflow and configuration for multiple platforms like Linux, MacOS and Windows ([e6a036d](https://github.com/Reaparr/Reaparr/commit/e6a036dbb0fa8d8205f0c6190547b6391853f7e7))
* **WebAPI:** Add scripts and configurations for desktop builds on Linux, MacOS, and Windows ([3169fff](https://github.com/Reaparr/Reaparr/commit/3169fff04257dd84c4ca44a2a04b36ce3666c424))


### Reverts

* **Web-UI:** Revert "improvements" ([cb481da](https://github.com/Reaparr/Reaparr/commit/cb481da31a34e222af0c69daf0fedb742b7b282f))
* **Web-UI:** Revert "improvements" ([359583a](https://github.com/Reaparr/Reaparr/commit/359583a165710fc0bfdfbe55729fac743e5202e5))

# [0.37.0](https://github.com/Reaparr/Reaparr/compare/v0.36.0...v0.37.0) (2026-03-31)


### Bug Fixes

* **WebAPI:** Accept GUID array payload for clear tasks endpoint ([04caa23](https://github.com/Reaparr/Reaparr/commit/04caa2394d5f2c5325eb0a20f4b178002356b8fd))
* **WebAPI:** Add Docker network hint to Sonarr/Radarr download client setup errors ([0ee8a69](https://github.com/Reaparr/Reaparr/commit/0ee8a697ec35759762ad2b153714f2ec7ff5936d))
* **WebAPI:** Add missing AllowStreamDownloader Bogus rule in FakeData ([5a97f72](https://github.com/Reaparr/Reaparr/commit/5a97f728e93eb5752b282a3aca8dfe1e3b4fcaaa))
* **Web-UI:** Add timeout to success notification after download task log deletion ([6b6bb7c](https://github.com/Reaparr/Reaparr/commit/6b6bb7c79ff6ef81276da08a4f47ba9960e6b410))
* **Web-UI:** Added timeout to misconfigured errors for sonarr/radarr integration ([1ef8be4](https://github.com/Reaparr/Reaparr/commit/1ef8be4f6c8ae93ab7b3924a24662b8b6e785250))
* **Web-UI:** Align actions column to start ([36eeba0](https://github.com/Reaparr/Reaparr/commit/36eeba0d922af34a5f3d8a3b1eb839f65739a932))
* **WebAPI:** Align downloader temp handling and move cleanup ([a6b524c](https://github.com/Reaparr/Reaparr/commit/a6b524c9d101742cf75d857932c48ca0b39aa251))
* **WebAPI:** Avoid destructuring unsafe API request payloads ([ffa36c0](https://github.com/Reaparr/Reaparr/commit/ffa36c089b192d9af7dd3a3d50ce4f857cda4d59))
* **WebAPI:** Avoid double disposal of dash wrapper ([a414b3c](https://github.com/Reaparr/Reaparr/commit/a414b3c4ef27d2c851565b835dafc610b63d1a90))
* **Web-UI:** Corrected the icon in the notifications ([590215d](https://github.com/Reaparr/Reaparr/commit/590215dffc7389bdab201d655addfce54e427e36))
* **WebAPI:** Deauthenticate Radarr/Sonarr on Reaparr restart to force them to reauthenticate and ensure no stale auth remains in Radarr/Sonarr ([af39934](https://github.com/Reaparr/Reaparr/commit/af39934cab64678f1b68661ab58cb0a43e73e76a))
* **Web-UI:** Don't show 0 byte sizes but instead show "-" as download speed in the downloads table ([f1da3c2](https://github.com/Reaparr/Reaparr/commit/f1da3c2d84fe0dac6bb53cacf62169b41992083b))
* **Web-UI:** Enforce strict DownloadPatch MessagePack tuple parsing ([a33b4d7](https://github.com/Reaparr/Reaparr/commit/a33b4d714566b713db55c6f85e8f379b4baa3c55))
* **WebAPI:** Ensure completed download patches report full progress ([a3d3f0a](https://github.com/Reaparr/Reaparr/commit/a3d3f0af09e30aa065e203bd3f7b82b8c0dda806))
* **WebAPI:** Fix double-delete, EF UNION translation, torrent delete regressions, and key-based delete refactor ([e7377a9](https://github.com/Reaparr/Reaparr/commit/e7377a9e9d946679b7455ebc3fc54fadf973f697))
* **WebAPI:** Fix the downloads getting stuck and not continuing ([de5671d](https://github.com/Reaparr/Reaparr/commit/de5671d1c0b56cdd5ecef219f5ac3d35777ef932))
* **WebAPI:** Fixed a bug that prevented completed downloads from moving to their destination if aborted ([12b56f4](https://github.com/Reaparr/Reaparr/commit/12b56f45ec74c72ff7d20f4f74391b16918a0470))
* **WebAPI:** Fixed a memory leak that happened due to incorrect disposal of downloading resources ([4d79097](https://github.com/Reaparr/Reaparr/commit/4d79097bde7a571df6ee04068edaec9e2e10fc4a))
* **WebAPI:** Fixed a minor count bug in generating tvshow fake data for testing ([da495e3](https://github.com/Reaparr/Reaparr/commit/da495e3e0cfc46e4e1d3343c1539ed4c8c8d68f3))
* **Web-UI:** Fixed all the broken documentation links due to the new Reaparr.rocks website ([9f35b77](https://github.com/Reaparr/Reaparr/commit/9f35b7704b825806a54c4edfc67ad3176395356d))
* **WebAPI:** Fixed an annoying bug where downloads through Radarr/Sonarr would leave the downloaded files behind in the download directory ([cecaf4a](https://github.com/Reaparr/Reaparr/commit/cecaf4a05a02c96c18bc692e55e259ae41dfeabe))
* **WebAPI:** Fixed an issue where if the stream downloader would detect a direct download plex decision, it would fail. Now it will correctly download it as direct instead of fail ([6474f8e](https://github.com/Reaparr/Reaparr/commit/6474f8e1383186d608b6122025c0432d77c38c8a))
* **WebAPI:** Fixed an issue where it would make a download as DownloadFinished prematurely ([e8f74c9](https://github.com/Reaparr/Reaparr/commit/e8f74c947429b8cb036369ac8646deeab6cbe65e))
* **WebAPI:** Fixed an issue where some Plex servers needed download=1 in the download url, and some dont, now Reaparr will try both options always ([cd9cc4b](https://github.com/Reaparr/Reaparr/commit/cd9cc4bde2e2b143140fa483167be30614d9cba1))
* **WebAPI:** Fixed an issue where the check all connections dialog would show Done at the start while still starting ([0de6aba](https://github.com/Reaparr/Reaparr/commit/0de6aba145de9d7134d062fbc872b3d253284a5c))
* **WebAPI:** Fixed several annoying DownloadTask bugs where pausing the tvShow would pause all children and breaking the download flow ([8b820d3](https://github.com/Reaparr/Reaparr/commit/8b820d34471fd06db63718f5da48fcf6251a435c))
* **WebAPI:** Fixed start/stop downloadtask commands on tvshow/season ([60f96f8](https://github.com/Reaparr/Reaparr/commit/60f96f8dd44469260ab92a46be6711f819d3c5cd))
* **Web-UI:** Fixed the annoying columns in the downloadstable changing width when updating its values ([eaba7c9](https://github.com/Reaparr/Reaparr/commit/eaba7c9473989a8c18f3d8f603b30126ff7dcd84))
* **WebAPI:** Fixed the download task not being marked as Server Unreachable when the download fails mid download due to server offline ([ce42c28](https://github.com/Reaparr/Reaparr/commit/ce42c284493864eae4d9a8b66f49796818728d17))
* **Web-UI:** Fixed the media quality icon to have a darker background to make the quality text better readable ([7ee1c75](https://github.com/Reaparr/Reaparr/commit/7ee1c7509c08dfcf20f2d53b18a11ab8cf407511))
* **WebAPI:** Fixed the over logging when using the stream downloader ([21f15a8](https://github.com/Reaparr/Reaparr/commit/21f15a822a5068cca6396e10004d8735c0ff785d))
* **Web-UI:** Fixed the progress not updating correctly in the front-end + added tests to avoid this ([446da78](https://github.com/Reaparr/Reaparr/commit/446da78d5456e95bbb5ea20397ceb182c344740c))
* **Web-UI:** Fixed the title of dialogs, when long, will overlap with the UI underneath ([361fdfa](https://github.com/Reaparr/Reaparr/commit/361fdfa8508f7e6a89739b688790a5a18f0f9118))
* **WebAPI:** Format download progress percentage to two decimal places ([3027924](https://github.com/Reaparr/Reaparr/commit/302792401124383c0412caaa8474949319426eb5))
* **WebAPI:** Handle download client errors and improve error logging ([a8b75cb](https://github.com/Reaparr/Reaparr/commit/a8b75cb5160863bd0c9a7c30b75910deafaa9db7))
* **WebAPI:** Handle download task deletion status and notify front-end ([540168c](https://github.com/Reaparr/Reaparr/commit/540168cd5bdfd27b077586e4903bca1dc7426e15))
* **WebAPI:** Handle glibc loader copy on arm64 ([2199edf](https://github.com/Reaparr/Reaparr/commit/2199edfc50b1691eed0a8d926fb11ea9703927de))
* **WebAPI:** Handle request timeout and bad gateway errors in HTTP client ([5b07ff0](https://github.com/Reaparr/Reaparr/commit/5b07ff032a3f41897203797c07fa239d565f3397))
* Improve Docker networking UX for Sonarr/Radarr integration ([#560](https://github.com/Reaparr/Reaparr/issues/560)) ([762184f](https://github.com/Reaparr/Reaparr/commit/762184fc000b1bc9d9b4cafd53d23356f944f331))
* **WebAPI:** Map DASH network timeouts to server unreachable ([6a015cc](https://github.com/Reaparr/Reaparr/commit/6a015cc461569339a08b15b6c5525568fe0ce221))
* **WebAPI:** Mark DASH downloads complete only after process exit ([2c09e8d](https://github.com/Reaparr/Reaparr/commit/2c09e8dbea159e4bbfe8c63ed325b78c2a39837f))
* **WebAPI:** Mask sensitive request fields in logs ([5bceb4d](https://github.com/Reaparr/Reaparr/commit/5bceb4dd5d996c924abca768f0687e12bc999375))
* **WebAPI:** Pausing a download task will now set the downloadspeed to zero ([4f44136](https://github.com/Reaparr/Reaparr/commit/4f44136e6c0fa72886b8ceac490e437812d88de7))
* **WebAPI:** Persist final progress before marking downloads paused ([8b03ee2](https://github.com/Reaparr/Reaparr/commit/8b03ee2765ba8e67260201e9cfc0717ae00900a7))
* **WebAPI:** Preserve DataReceived on completed downloads ([225ce1f](https://github.com/Reaparr/Reaparr/commit/225ce1f3641aef5e3d18487df07834e04f410a81))
* **WebAPI:** Preserve direct download completion progress ([24983fa](https://github.com/Reaparr/Reaparr/commit/24983fa32dd758ffe489fb7bce8a45de7bb42429))
* **WebAPI:** Prevent cleanup from deleting shared download folders ([105f334](https://github.com/Reaparr/Reaparr/commit/105f334eab15c1a58d9b1590e3bab36c397d6a10))
* **WebAPI:** Prevent double disposal of PlexDownloadClient during shutdown ([383cf27](https://github.com/Reaparr/Reaparr/commit/383cf27b0770a47487cc1fc19fce37370117ec33))
* **WebAPI:** Prevent the DownloadQueue to continue downloading when the server is offline ([8e1525f](https://github.com/Reaparr/Reaparr/commit/8e1525f89612e338b49d8d82db02c8fc210f7187))
* **Web-UI:** Remove any casts from SignalR patch parsing ([673b474](https://github.com/Reaparr/Reaparr/commit/673b474272050f89201c5573947d1572d049832b))
* **WebAPI:** Remove invalid DirectoryMeta includes from torrent queries ([d77ebe9](https://github.com/Reaparr/Reaparr/commit/d77ebe97691814d7e1d604cd9cca07f06c653221))
* **WebAPI:** Remove orphaned download task parents after child cleanup ([029fafd](https://github.com/Reaparr/Reaparr/commit/029fafd4ec4ef43dbe7b2f25e7971ecc4f8d4007))
* **WebAPI:** Replace HttpClientHandler with SocketsHttpHandler for proper TLS negotiation ([b584aa3](https://github.com/Reaparr/Reaparr/commit/b584aa343e3561f9e03fcfcb8c58a65a1abece67))
* **WebAPI:** Replace pre-allocated stream with directory creation and disk space check before downloads ([77d1f6e](https://github.com/Reaparr/Reaparr/commit/77d1f6e9ef9e14d7c4d25df7f0d51e4182979ee8))
* **WebAPI:** Reset paused task progress and prioritize unreachable tasks ([369db11](https://github.com/Reaparr/Reaparr/commit/369db11599037af1dc6c45ded609c64731299e27))
* **WebAPI:** Resolve ambiguous Result.Try overload in DashMpdCliWrapper event loop ([a820eb8](https://github.com/Reaparr/Reaparr/commit/a820eb8a7ae38535c9bb6be9aac5949ba8d46405))
* **WebAPI:** Resolved issue where Sonarr/Radarr would send delete all and nothing would happen ([94de81b](https://github.com/Reaparr/Reaparr/commit/94de81bfcb02c44220c8aacdafddf40ac8e19387))
* **WebAPI:** Set FullTitle for PlexMovie in mapper ([801396f](https://github.com/Reaparr/Reaparr/commit/801396f43b9022bda20e37217c7219878085777a))
* **Web-UI:** Show dynamic callback URL alert in Sonarr/Radarr integration settings ([8ec2b5e](https://github.com/Reaparr/Reaparr/commit/8ec2b5ed73a71b84a5c7737aed02ca3331f98ecb))
* **Web-UI:** Show server success when any connection ok ([58a54cf](https://github.com/Reaparr/Reaparr/commit/58a54cf6de61e5ae4ea7d24614a1ccae34cce297))
* **WebAPI:** Skip pausing download tasks that are not actively downloading ([45fc87b](https://github.com/Reaparr/Reaparr/commit/45fc87be0feb95647d3774e701daa4072d32880c))
* **WebAPI:** Some episodes of tv show would crash the download process when downloading. This is now fixed ([2bdbfd1](https://github.com/Reaparr/Reaparr/commit/2bdbfd15fe554b86f1f3ec64cf8ca3ca532e0fa4))
* **Web-UI:** Update Discord invite link ([8ba4f73](https://github.com/Reaparr/Reaparr/commit/8ba4f739f45853cf14e74488cda4b6ce0a7aa6c1))
* **WebAPI:** Update file transfer percentage during download move ([ea08362](https://github.com/Reaparr/Reaparr/commit/ea083626022dcc3d8f41e93dc4aaf4e2584aff27))


### Features

* **Web-UI:** A PlexServer can now be paused in its entirety by pressing the pause button in the DownloadTable ([8479ee2](https://github.com/Reaparr/Reaparr/commit/8479ee27fc85213357a7fae3894ca906a3383a2e))
* **Web-UI:** Add glowing tooltip styling for log levels ([2824e95](https://github.com/Reaparr/Reaparr/commit/2824e955d49be6acc918bfca5c215a19a9170eee))
* **Web-UI:** Added a timeline with filter options to the logging visible in the Download details dialog ([c36c9cb](https://github.com/Reaparr/Reaparr/commit/c36c9cb33505f3ae649d44b0f02506b0c7b9b513))
* **Web-UI:** Added a toggle to enable the stream downloader ([7930cad](https://github.com/Reaparr/Reaparr/commit/7930cad12d7360ca04eb192dfbee201d1c4bb116))
* **Web-UI:** Added an notification to the Sonarr/Radarr integration screen about the reverse proxy setup to do that first ([62e8593](https://github.com/Reaparr/Reaparr/commit/62e8593c90d253647541952f47e5b7a969395b6a))
* **Web-UI:** Change the default sorting for the Download task logs from new to old, from top to bottom ([b8e0acb](https://github.com/Reaparr/Reaparr/commit/b8e0acb17ad0bf61d8bd820e924a6f59227fbd79))
* **WebAPI:** Downloading with the stream downloader will now name it correctly based on the transcoded quality ([9b4805f](https://github.com/Reaparr/Reaparr/commit/9b4805f98b2925a5c58e2fc56a2ad1f31e18b06f))
* **Web-UI:** Improved the notifications to be compatible with the house style ([b7add9c](https://github.com/Reaparr/Reaparr/commit/b7add9c512548511d719165545485ebd17317c19))
* **Web-UI:** Moved the check all connections button to the Server Connections tab in the Plex server settings ([e2d4028](https://github.com/Reaparr/Reaparr/commit/e2d4028c9c34aadb15f38f32e3d09c48b2135ebf))
* **Web-UI:** Registering a Plex account with an authentication token, will now use the e-mail of that token as the display name, if the display name is empty ([f6acb75](https://github.com/Reaparr/Reaparr/commit/f6acb75907b030317e392d3f94c0be386c0800f3))
* **Web-UI:** Removed the DownloadBar and moved the clear completed button to each individual server downloads table ([4bbf531](https://github.com/Reaparr/Reaparr/commit/4bbf5316a1c01c44e3863ac2ceccbdd2d6fd8f3e))
* **Web-UI:** Warn users to read docs before enabling stream downloader ([af8c971](https://github.com/Reaparr/Reaparr/commit/af8c97167fa013f051056b4f833808dde8908d19))
* **WebAPI:** Wire up stream downloader selection and fallback in DownloadJob ([102d755](https://github.com/Reaparr/Reaparr/commit/102d75570c32e69465eec4008bea7750cb0b2c78))


### Performance Improvements

* **WebAPI:** Immediately broadcast first download progress to front-end ([4929d85](https://github.com/Reaparr/Reaparr/commit/4929d8572179ca0241b2f33ecd1dba7d9fd78c99))
* **Web-UI:** Improved download task progress update performance massively, by only sending the delta instead of the entire download task tree on every progress update ([f17bba8](https://github.com/Reaparr/Reaparr/commit/f17bba8c2e57746f7314f2a6f0a88e904be3dd3b))
* **WebAPI:** Incredible memory optimization when downloading media, instead of Reaparr using 1gb of memory it now uses around a 100mb! ([4c0bf42](https://github.com/Reaparr/Reaparr/commit/4c0bf420a3931ca84ad3478a57ca7cef0a279247))
* **WebAPI:** Split out the log tables based on the mediafile type, this is to increase performance of retrieiving DownloadTask logs ([48a6dd9](https://github.com/Reaparr/Reaparr/commit/48a6dd90e20e8323e18a0fd78c581b5c1f258809))
* **WebAPI:** Split out the log tables based on the mediafile type, this is to increase performance of retrieiving DownloadTask logs ([61635c4](https://github.com/Reaparr/Reaparr/commit/61635c49e3ea9451d842811a54d5d6528fbdd7e2))
* **WebAPI:** The starting of a download now happens much faster, from 11 secondes in some cases to 2 seconds ([0ed8171](https://github.com/Reaparr/Reaparr/commit/0ed81713dcb221498d7d8d50e9359e05fd39ac95))


### Reverts

* Revert "build(WebAPI): Added IsDownloadsPausedByUser to PlexServer table" ([571db66](https://github.com/Reaparr/Reaparr/commit/571db6610a5c4efd22ec1710b894dd9fad146a3c))

# [0.37.0-dev.5](https://github.com/Reaparr/Reaparr/compare/v0.37.0-dev.4...v0.37.0-dev.5) (2026-03-31)


### Bug Fixes

* **WebAPI:** Add Docker network hint to Sonarr/Radarr download client setup errors ([0ee8a69](https://github.com/Reaparr/Reaparr/commit/0ee8a697ec35759762ad2b153714f2ec7ff5936d))
* **WebAPI:** Deauthenticate Radarr/Sonarr on Reaparr restart to force them to reauthenticate and ensure no stale auth remains in Radarr/Sonarr ([af39934](https://github.com/Reaparr/Reaparr/commit/af39934cab64678f1b68661ab58cb0a43e73e76a))
* **WebAPI:** Fixed an annoying bug where downloads through Radarr/Sonarr would leave the downloaded files behind in the download directory ([cecaf4a](https://github.com/Reaparr/Reaparr/commit/cecaf4a05a02c96c18bc692e55e259ae41dfeabe))
* **WebAPI:** Fixed an issue where if the stream downloader would detect a direct download plex decision, it would fail. Now it will correctly download it as direct instead of fail ([6474f8e](https://github.com/Reaparr/Reaparr/commit/6474f8e1383186d608b6122025c0432d77c38c8a))
* **WebAPI:** Fixed the download task not being marked as Server Unreachable when the download fails mid download due to server offline ([ce42c28](https://github.com/Reaparr/Reaparr/commit/ce42c284493864eae4d9a8b66f49796818728d17))
* **WebAPI:** Handle download client errors and improve error logging ([a8b75cb](https://github.com/Reaparr/Reaparr/commit/a8b75cb5160863bd0c9a7c30b75910deafaa9db7))
* **WebAPI:** Handle download task deletion status and notify front-end ([540168c](https://github.com/Reaparr/Reaparr/commit/540168cd5bdfd27b077586e4903bca1dc7426e15))
* Improve Docker networking UX for Sonarr/Radarr integration ([#560](https://github.com/Reaparr/Reaparr/issues/560)) ([762184f](https://github.com/Reaparr/Reaparr/commit/762184fc000b1bc9d9b4cafd53d23356f944f331))
* **WebAPI:** Prevent the DownloadQueue to continue downloading when the server is offline ([8e1525f](https://github.com/Reaparr/Reaparr/commit/8e1525f89612e338b49d8d82db02c8fc210f7187))
* **WebAPI:** Remove invalid DirectoryMeta includes from torrent queries ([d77ebe9](https://github.com/Reaparr/Reaparr/commit/d77ebe97691814d7e1d604cd9cca07f06c653221))
* **Web-UI:** Show dynamic callback URL alert in Sonarr/Radarr integration settings ([8ec2b5e](https://github.com/Reaparr/Reaparr/commit/8ec2b5ed73a71b84a5c7737aed02ca3331f98ecb))
* **WebAPI:** Some episodes of tv show would crash the download process when downloading. This is now fixed ([2bdbfd1](https://github.com/Reaparr/Reaparr/commit/2bdbfd15fe554b86f1f3ec64cf8ca3ca532e0fa4))
* **Web-UI:** Update Discord invite link ([8ba4f73](https://github.com/Reaparr/Reaparr/commit/8ba4f739f45853cf14e74488cda4b6ce0a7aa6c1))

# [0.37.0-dev.4](https://github.com/Reaparr/Reaparr/compare/v0.37.0-dev.3...v0.37.0-dev.4) (2026-03-17)


### Bug Fixes

* **WebAPI:** Ensure completed download patches report full progress ([a3d3f0a](https://github.com/Reaparr/Reaparr/commit/a3d3f0af09e30aa065e203bd3f7b82b8c0dda806))
* **WebAPI:** Fix double-delete, EF UNION translation, torrent delete regressions, and key-based delete refactor ([e7377a9](https://github.com/Reaparr/Reaparr/commit/e7377a9e9d946679b7455ebc3fc54fadf973f697))
* **WebAPI:** Fix the downloads getting stuck and not continuing ([de5671d](https://github.com/Reaparr/Reaparr/commit/de5671d1c0b56cdd5ecef219f5ac3d35777ef932))
* **WebAPI:** Format download progress percentage to two decimal places ([3027924](https://github.com/Reaparr/Reaparr/commit/302792401124383c0412caaa8474949319426eb5))
* **WebAPI:** Handle request timeout and bad gateway errors in HTTP client ([5b07ff0](https://github.com/Reaparr/Reaparr/commit/5b07ff032a3f41897203797c07fa239d565f3397))
* **WebAPI:** Preserve direct download completion progress ([24983fa](https://github.com/Reaparr/Reaparr/commit/24983fa32dd758ffe489fb7bce8a45de7bb42429))
* **WebAPI:** Replace pre-allocated stream with directory creation and disk space check before downloads ([77d1f6e](https://github.com/Reaparr/Reaparr/commit/77d1f6e9ef9e14d7c4d25df7f0d51e4182979ee8))
* **WebAPI:** Update file transfer percentage during download move ([ea08362](https://github.com/Reaparr/Reaparr/commit/ea083626022dcc3d8f41e93dc4aaf4e2584aff27))


### Performance Improvements

* **WebAPI:** The starting of a download now happens much faster, from 11 secondes in some cases to 2 seconds ([0ed8171](https://github.com/Reaparr/Reaparr/commit/0ed81713dcb221498d7d8d50e9359e05fd39ac95))

# [0.37.0-dev.3](https://github.com/Reaparr/Reaparr/compare/v0.37.0-dev.2...v0.37.0-dev.3) (2026-03-12)


### Bug Fixes

* **Web-UI:** Add timeout to success notification after download task log deletion ([6b6bb7c](https://github.com/Reaparr/Reaparr/commit/6b6bb7c79ff6ef81276da08a4f47ba9960e6b410))
* **Web-UI:** Added timeout to misconfigured errors for sonarr/radarr integration ([1ef8be4](https://github.com/Reaparr/Reaparr/commit/1ef8be4f6c8ae93ab7b3924a24662b8b6e785250))
* **WebAPI:** Avoid double disposal of dash wrapper ([a414b3c](https://github.com/Reaparr/Reaparr/commit/a414b3c4ef27d2c851565b835dafc610b63d1a90))
* **Web-UI:** Corrected the icon in the notifications ([590215d](https://github.com/Reaparr/Reaparr/commit/590215dffc7389bdab201d655addfce54e427e36))
* **Web-UI:** Enforce strict DownloadPatch MessagePack tuple parsing ([a33b4d7](https://github.com/Reaparr/Reaparr/commit/a33b4d714566b713db55c6f85e8f379b4baa3c55))
* **WebAPI:** Fixed an issue where some Plex servers needed download=1 in the download url, and some dont, now Reaparr will try both options always ([cd9cc4b](https://github.com/Reaparr/Reaparr/commit/cd9cc4bde2e2b143140fa483167be30614d9cba1))
* **Web-UI:** Fixed the media quality icon to have a darker background to make the quality text better readable ([7ee1c75](https://github.com/Reaparr/Reaparr/commit/7ee1c7509c08dfcf20f2d53b18a11ab8cf407511))
* **WebAPI:** Fixed the over logging when using the stream downloader ([21f15a8](https://github.com/Reaparr/Reaparr/commit/21f15a822a5068cca6396e10004d8735c0ff785d))
* **Web-UI:** Fixed the progress not updating correctly in the front-end + added tests to avoid this ([446da78](https://github.com/Reaparr/Reaparr/commit/446da78d5456e95bbb5ea20397ceb182c344740c))
* **Web-UI:** Fixed the title of dialogs, when long, will overlap with the UI underneath ([361fdfa](https://github.com/Reaparr/Reaparr/commit/361fdfa8508f7e6a89739b688790a5a18f0f9118))
* **WebAPI:** Map DASH network timeouts to server unreachable ([6a015cc](https://github.com/Reaparr/Reaparr/commit/6a015cc461569339a08b15b6c5525568fe0ce221))
* **WebAPI:** Mark DASH downloads complete only after process exit ([2c09e8d](https://github.com/Reaparr/Reaparr/commit/2c09e8dbea159e4bbfe8c63ed325b78c2a39837f))
* **WebAPI:** Persist final progress before marking downloads paused ([8b03ee2](https://github.com/Reaparr/Reaparr/commit/8b03ee2765ba8e67260201e9cfc0717ae00900a7))


### Features

* **WebAPI:** Downloading with the stream downloader will now name it correctly based on the transcoded quality ([9b4805f](https://github.com/Reaparr/Reaparr/commit/9b4805f98b2925a5c58e2fc56a2ad1f31e18b06f))
* **Web-UI:** Improved the notifications to be compatible with the house style ([b7add9c](https://github.com/Reaparr/Reaparr/commit/b7add9c512548511d719165545485ebd17317c19))
* **Web-UI:** Warn users to read docs before enabling stream downloader ([af8c971](https://github.com/Reaparr/Reaparr/commit/af8c97167fa013f051056b4f833808dde8908d19))

# [0.37.0-dev.2](https://github.com/Reaparr/Reaparr/compare/v0.37.0-dev.1...v0.37.0-dev.2) (2026-03-09)


### Bug Fixes

* **WebAPI:** Accept GUID array payload for clear tasks endpoint ([04caa23](https://github.com/Reaparr/Reaparr/commit/04caa2394d5f2c5325eb0a20f4b178002356b8fd))
* **Web-UI:** Align actions column to start ([36eeba0](https://github.com/Reaparr/Reaparr/commit/36eeba0d922af34a5f3d8a3b1eb839f65739a932))
* **WebAPI:** Align downloader temp handling and move cleanup ([a6b524c](https://github.com/Reaparr/Reaparr/commit/a6b524c9d101742cf75d857932c48ca0b39aa251))
* **WebAPI:** Avoid destructuring unsafe API request payloads ([ffa36c0](https://github.com/Reaparr/Reaparr/commit/ffa36c089b192d9af7dd3a3d50ce4f857cda4d59))
* **Web-UI:** Don't show 0 byte sizes but instead show "-" as download speed in the downloads table ([f1da3c2](https://github.com/Reaparr/Reaparr/commit/f1da3c2d84fe0dac6bb53cacf62169b41992083b))
* **WebAPI:** Fixed a memory leak that happened due to incorrect disposal of downloading resources ([4d79097](https://github.com/Reaparr/Reaparr/commit/4d79097bde7a571df6ee04068edaec9e2e10fc4a))
* **WebAPI:** Fixed a minor count bug in generating tvshow fake data for testing ([da495e3](https://github.com/Reaparr/Reaparr/commit/da495e3e0cfc46e4e1d3343c1539ed4c8c8d68f3))
* **Web-UI:** Fixed all the broken documentation links due to the new Reaparr.rocks website ([9f35b77](https://github.com/Reaparr/Reaparr/commit/9f35b7704b825806a54c4edfc67ad3176395356d))
* **WebAPI:** Fixed an issue where it would make a download as DownloadFinished prematurely ([e8f74c9](https://github.com/Reaparr/Reaparr/commit/e8f74c947429b8cb036369ac8646deeab6cbe65e))
* **WebAPI:** Fixed an issue where the check all connections dialog would show Done at the start while still starting ([0de6aba](https://github.com/Reaparr/Reaparr/commit/0de6aba145de9d7134d062fbc872b3d253284a5c))
* **WebAPI:** Fixed several annoying DownloadTask bugs where pausing the tvShow would pause all children and breaking the download flow ([8b820d3](https://github.com/Reaparr/Reaparr/commit/8b820d34471fd06db63718f5da48fcf6251a435c))
* **WebAPI:** Fixed start/stop downloadtask commands on tvshow/season ([60f96f8](https://github.com/Reaparr/Reaparr/commit/60f96f8dd44469260ab92a46be6711f819d3c5cd))
* **Web-UI:** Fixed the annoying columns in the downloadstable changing width when updating its values ([eaba7c9](https://github.com/Reaparr/Reaparr/commit/eaba7c9473989a8c18f3d8f603b30126ff7dcd84))
* **WebAPI:** Handle glibc loader copy on arm64 ([2199edf](https://github.com/Reaparr/Reaparr/commit/2199edfc50b1691eed0a8d926fb11ea9703927de))
* **WebAPI:** Mask sensitive request fields in logs ([5bceb4d](https://github.com/Reaparr/Reaparr/commit/5bceb4dd5d996c924abca768f0687e12bc999375))
* **WebAPI:** Pausing a download task will now set the downloadspeed to zero ([4f44136](https://github.com/Reaparr/Reaparr/commit/4f44136e6c0fa72886b8ceac490e437812d88de7))
* **WebAPI:** Preserve DataReceived on completed downloads ([225ce1f](https://github.com/Reaparr/Reaparr/commit/225ce1f3641aef5e3d18487df07834e04f410a81))
* **WebAPI:** Prevent cleanup from deleting shared download folders ([105f334](https://github.com/Reaparr/Reaparr/commit/105f334eab15c1a58d9b1590e3bab36c397d6a10))
* **WebAPI:** Prevent double disposal of PlexDownloadClient during shutdown ([383cf27](https://github.com/Reaparr/Reaparr/commit/383cf27b0770a47487cc1fc19fce37370117ec33))
* **Web-UI:** Remove any casts from SignalR patch parsing ([673b474](https://github.com/Reaparr/Reaparr/commit/673b474272050f89201c5573947d1572d049832b))
* **WebAPI:** Remove orphaned download task parents after child cleanup ([029fafd](https://github.com/Reaparr/Reaparr/commit/029fafd4ec4ef43dbe7b2f25e7971ecc4f8d4007))
* **WebAPI:** Reset paused task progress and prioritize unreachable tasks ([369db11](https://github.com/Reaparr/Reaparr/commit/369db11599037af1dc6c45ded609c64731299e27))
* **WebAPI:** Resolve ambiguous Result.Try overload in DashMpdCliWrapper event loop ([a820eb8](https://github.com/Reaparr/Reaparr/commit/a820eb8a7ae38535c9bb6be9aac5949ba8d46405))
* **WebAPI:** Resolved issue where Sonarr/Radarr would send delete all and nothing would happen ([94de81b](https://github.com/Reaparr/Reaparr/commit/94de81bfcb02c44220c8aacdafddf40ac8e19387))
* **WebAPI:** Set FullTitle for PlexMovie in mapper ([801396f](https://github.com/Reaparr/Reaparr/commit/801396f43b9022bda20e37217c7219878085777a))
* **Web-UI:** Show server success when any connection ok ([58a54cf](https://github.com/Reaparr/Reaparr/commit/58a54cf6de61e5ae4ea7d24614a1ccae34cce297))
* **WebAPI:** Skip pausing download tasks that are not actively downloading ([45fc87b](https://github.com/Reaparr/Reaparr/commit/45fc87be0feb95647d3774e701daa4072d32880c))


### Features

* **Web-UI:** A PlexServer can now be paused in its entirety by pressing the pause button in the DownloadTable ([8479ee2](https://github.com/Reaparr/Reaparr/commit/8479ee27fc85213357a7fae3894ca906a3383a2e))
* **Web-UI:** Add glowing tooltip styling for log levels ([2824e95](https://github.com/Reaparr/Reaparr/commit/2824e955d49be6acc918bfca5c215a19a9170eee))
* **Web-UI:** Added a timeline with filter options to the logging visible in the Download details dialog ([c36c9cb](https://github.com/Reaparr/Reaparr/commit/c36c9cb33505f3ae649d44b0f02506b0c7b9b513))
* **Web-UI:** Added an notification to the Sonarr/Radarr integration screen about the reverse proxy setup to do that first ([62e8593](https://github.com/Reaparr/Reaparr/commit/62e8593c90d253647541952f47e5b7a969395b6a))
* **Web-UI:** Change the default sorting for the Download task logs from new to old, from top to bottom ([b8e0acb](https://github.com/Reaparr/Reaparr/commit/b8e0acb17ad0bf61d8bd820e924a6f59227fbd79))
* **Web-UI:** Moved the check all connections button to the Server Connections tab in the Plex server settings ([e2d4028](https://github.com/Reaparr/Reaparr/commit/e2d4028c9c34aadb15f38f32e3d09c48b2135ebf))
* **Web-UI:** Registering a Plex account with an authentication token, will now use the e-mail of that token as the display name, if the display name is empty ([f6acb75](https://github.com/Reaparr/Reaparr/commit/f6acb75907b030317e392d3f94c0be386c0800f3))
* **Web-UI:** Removed the DownloadBar and moved the clear completed button to each individual server downloads table ([4bbf531](https://github.com/Reaparr/Reaparr/commit/4bbf5316a1c01c44e3863ac2ceccbdd2d6fd8f3e))


### Performance Improvements

* **WebAPI:** Immediately broadcast first download progress to front-end ([4929d85](https://github.com/Reaparr/Reaparr/commit/4929d8572179ca0241b2f33ecd1dba7d9fd78c99))
* **Web-UI:** Improved download task progress update performance massively, by only sending the delta instead of the entire download task tree on every progress update ([f17bba8](https://github.com/Reaparr/Reaparr/commit/f17bba8c2e57746f7314f2a6f0a88e904be3dd3b))
* **WebAPI:** Incredible memory optimization when downloading media, instead of Reaparr using 1gb of memory it now uses around a 100mb! ([4c0bf42](https://github.com/Reaparr/Reaparr/commit/4c0bf420a3931ca84ad3478a57ca7cef0a279247))
* **WebAPI:** Split out the log tables based on the mediafile type, this is to increase performance of retrieiving DownloadTask logs ([48a6dd9](https://github.com/Reaparr/Reaparr/commit/48a6dd90e20e8323e18a0fd78c581b5c1f258809))
* **WebAPI:** Split out the log tables based on the mediafile type, this is to increase performance of retrieiving DownloadTask logs ([61635c4](https://github.com/Reaparr/Reaparr/commit/61635c49e3ea9451d842811a54d5d6528fbdd7e2))


### Reverts

* Revert "build(WebAPI): Added IsDownloadsPausedByUser to PlexServer table" ([571db66](https://github.com/Reaparr/Reaparr/commit/571db6610a5c4efd22ec1710b894dd9fad146a3c))

# [0.37.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.36.0...v0.37.0-dev.1) (2026-02-26)


### Bug Fixes

* **WebAPI:** Add missing AllowStreamDownloader Bogus rule in FakeData ([5a97f72](https://github.com/Reaparr/Reaparr/commit/5a97f728e93eb5752b282a3aca8dfe1e3b4fcaaa))
* **WebAPI:** Fixed a bug that prevented completed downloads from moving to their destination if aborted ([12b56f4](https://github.com/Reaparr/Reaparr/commit/12b56f45ec74c72ff7d20f4f74391b16918a0470))
* **WebAPI:** Replace HttpClientHandler with SocketsHttpHandler for proper TLS negotiation ([b584aa3](https://github.com/Reaparr/Reaparr/commit/b584aa343e3561f9e03fcfcb8c58a65a1abece67))


### Features

* **Web-UI:** Added a toggle to enable the stream downloader ([7930cad](https://github.com/Reaparr/Reaparr/commit/7930cad12d7360ca04eb192dfbee201d1c4bb116))
* **WebAPI:** Wire up stream downloader selection and fallback in DownloadJob ([102d755](https://github.com/Reaparr/Reaparr/commit/102d75570c32e69465eec4008bea7750cb0b2c78))

# [0.36.0](https://github.com/Reaparr/Reaparr/compare/v0.35.0...v0.36.0) (2026-02-24)


### Bug Fixes

* **WebAPI:** Add download parameter to download URL, this might in some cases fix an empty download response ([#516](https://github.com/Reaparr/Reaparr/issues/516)) ([1eb56b9](https://github.com/Reaparr/Reaparr/commit/1eb56b902d3ac8b1a1c5692daebd49c5dfdb1059))
* **WebAPI:** Add download parameter to download URL, this might in some cases fix an empty download response ([73d4d80](https://github.com/Reaparr/Reaparr/commit/73d4d803e40e8045131ed24389ac02d62c3ba5ed))
* **Web-UI:** Adjust help row label white-space property ([f11e062](https://github.com/Reaparr/Reaparr/commit/f11e06206adbd397219430c6a257dcc6241ebc08))
* **WebAPI:** Align qBittorrent download client integration ([9e14ac8](https://github.com/Reaparr/Reaparr/commit/9e14ac891f28ce2efc0eb6c70dfff3e64db274e8))
* **WebAPI:** Align qBittorrent v2 polling payloads ([87e5404](https://github.com/Reaparr/Reaparr/commit/87e54041b4aa97a0508500c3acb25a7685d2070c))
* **WebAPI:** Allow retrying stuck DownloadFinished and MoveError tasks via Start action ([9ed9977](https://github.com/Reaparr/Reaparr/commit/9ed9977e6c5f58d9b01a9634894f034c9a2a3cd7))
* **WebAPI:** Await SignalR progress callbacks to prevent dropped notifications during library sync ([772dc39](https://github.com/Reaparr/Reaparr/commit/772dc3986921ced94093a8eacd8dc4fe79a47465))
* **Web-UI:** Correct order of title and text in Radarr and Sonarr connection help rows ([0e4bb9b](https://github.com/Reaparr/Reaparr/commit/0e4bb9bcfe4269f89ea37f1a83f9bf96e3daba8f))
* **WebAPI:** Delete download tasks after torrent delete ([23dffc3](https://github.com/Reaparr/Reaparr/commit/23dffc3786215b70d5d4cadaba277fe2b13d6734))
* **BackgroundJobs:** Dispatch CheckQueuedPlexLibraryToSyncCommand when server is offline ([f57ad23](https://github.com/Reaparr/Reaparr/commit/f57ad2391bec3f092af9c183598df336d1e7c9eb))
* **WebAPI:** Ensured the Sonarr/Radarr setup integration uses the ReverseProxy settings and works when Reaparr is behind a reverse proxy ([6e6e287](https://github.com/Reaparr/Reaparr/commit/6e6e2873cd11c664537db152c1f3c94b4645b0f0))
* **WebAPI:** Fix concurrent DbContext threading issue in DownloadClientAuthenticationPreProcessor ([ec44af6](https://github.com/Reaparr/Reaparr/commit/ec44af63fd94500ede344d144dd3ecc9d1209b94))
* **Application:** Fix flaky DownloadWorker retry test due to Polly backoff accumulation ([d16bf1d](https://github.com/Reaparr/Reaparr/commit/d16bf1d2612911dae6e4ff2e78b2a6d78bfb4573))
* **Tests:** Fix flaky SQLite in-memory database teardown in BaseUnitTest ([fe91cc2](https://github.com/Reaparr/Reaparr/commit/fe91cc20053e8fa641ec0eef9b720ffc59b679ea))
* **Web-UI:** fix gap below poster image wrapper when fallback is shown ([d45533e](https://github.com/Reaparr/Reaparr/commit/d45533e63d9f9b9d4f207148e4f131b9d25524bb))
* **Web-UI:** Fix getIsSorted returning true for NoSort state and add mediaOverviewStore unit tests ([7028ca4](https://github.com/Reaparr/Reaparr/commit/7028ca4f433a42fe7d219405b4e41bf213aff4f7))
* **WebAPI:** Fix O(n×m) hang in ToHashKeyDictionary during library sync ([#533](https://github.com/Reaparr/Reaparr/issues/533)) ([76687fc](https://github.com/Reaparr/Reaparr/commit/76687fce3d12bb1c464963b78e207eb61aa0057d))
* **WebAPI:** Fix O(n×m) hang in ToHashKeyDictionary during library sync ([87b6904](https://github.com/Reaparr/Reaparr/commit/87b6904c389a7c7f8f77be7225bbf09122693d73))
* **WebAPI:** Fix SingleOrDefault exception when OR query matches multiple media data rows ([69caa82](https://github.com/Reaparr/Reaparr/commit/69caa8215faa8bb4538f2b6be0113dead8932bcb))
* **Web-UI:** Fix useI18n called in invalid composition context in MediaOverviewStore ([e756260](https://github.com/Reaparr/Reaparr/commit/e756260643a6249879f4d3d07b732b5887d976eb))
* **Web-UI:** Fixed a bug where the scroll index was incorrect for alternatives sorts such as year, updatedAt etc ([525ce3e](https://github.com/Reaparr/Reaparr/commit/525ce3e1a4fb6dcef6db706c4723a6ac0c9cf810))
* **Web-UI:** Fixed a bug where the scroll index was incorrect size ([354de4a](https://github.com/Reaparr/Reaparr/commit/354de4a5de790dff4b428520003097f454cfd409))
* **WebAPI:** Fixed an annoying issue where DownloadTasks would stay stuck on DownloadFinished, now Reaparr will correct itself and finish moving everything ([dbe116a](https://github.com/Reaparr/Reaparr/commit/dbe116a0d85d039cfbd63bbd1a795157731c0c40))
* **WebAPI:** Fixed an annoying issue where Sonarr/Radarr would hold onto an expired cookie which meant it couldn't connect, now it will refresh automatically on expired authentication ([5201c41](https://github.com/Reaparr/Reaparr/commit/5201c414fc814262a2cff1ddc5fd7573178dfd51))
* **WebAPI:** Fixed an issue where the hoster domainname of Reaparr was not forwarder correctly when setting up Sonarr/Radarr ([d0a588b](https://github.com/Reaparr/Reaparr/commit/d0a588bf1fbd49278a252a6ca259c4a50bd04d4f))
* **Web-UI:** Fixed an issue where the Posters would not be centered on the screen depending on the window size ([36f0e5b](https://github.com/Reaparr/Reaparr/commit/36f0e5b2db045fb9272f5b4e281bd40c24d697b0))
* **WebAPI:** Fixed an issue where the syncing of a huge Plex library 100.000+ movies would hang and silently crash ([4bb1d47](https://github.com/Reaparr/Reaparr/commit/4bb1d4734a0e36b760cc2e4081d8e07eec72dedb))
* **Web-UI:** Fixed an visual issue where in Brave/Microsoft Edge the download speed limit and download table would be white instead of the correct color. Also improved the checkboxes on the download table ([f8a3da1](https://github.com/Reaparr/Reaparr/commit/f8a3da1caf4cc41562874f7106b4b29be4a0d6c1))
* **WebAPI:** Fixed downloads through Sonarr/Radarr not kept in the downloads folder ([eb013e7](https://github.com/Reaparr/Reaparr/commit/eb013e7ec9894c8480394de99755957476a01ba1))
* **WebAPI:** Fixed dupplicate changelog description in Discord notifications ([d2a9e71](https://github.com/Reaparr/Reaparr/commit/d2a9e71d0baf051724d886b14d1a543330dc9348))
* **WebAPI:** Fixed incorrect download urls being generated for Radarr/Sonarr, missing the DownloadTorrent path ([4c1818c](https://github.com/Reaparr/Reaparr/commit/4c1818c980d616e726e64bc2fd43618ed267ff2c))
* **WebAPI:** Fixed Reaparr not being able to set the DownloadClient in Sonarr and Radarr ([ab53a06](https://github.com/Reaparr/Reaparr/commit/ab53a06cc15551992719284ec4050874165b6679))
* **WebAPI:** Fixed Sonarr/Radarr not being able to delete or remove a downloadtask in progress ([807c56e](https://github.com/Reaparr/Reaparr/commit/807c56e0d167f598af50a867b7075907b30f8c30))
* **WebAPI:** Fixed the indexer returning results from offline servers, this is now always only online servers ([3e204f8](https://github.com/Reaparr/Reaparr/commit/3e204f8112e857e82b4b3bc3fbaf8ba964e99a44))
* **Web-UI:** Fixed the login screen flashing for a split second after logging in, now the transition is smooth ([ed164e4](https://github.com/Reaparr/Reaparr/commit/ed164e4ee0a4a84b8e5322d15d70ac91f9f298f3))
* **Web-UI:** Fixed the mask server name and mask library names settings not working ([46dc2a2](https://github.com/Reaparr/Reaparr/commit/46dc2a2d117543edce08ff850872cade0158426a))
* **WebAPI:** Fixed the missing intermediate download path when sending progress to Sonarr/Radarr, and corrected the percentage count ([0ae4b04](https://github.com/Reaparr/Reaparr/commit/0ae4b04395094c507e32894fef1deced9577a077))
* **Web-UI:** Fixed the poster table not rendering when there are more than 250.000 posters being loaded ([3c451b1](https://github.com/Reaparr/Reaparr/commit/3c451b1bac4d19f739b5248e8ebbdcaee96370dd))
* **Web-UI:** Fixed the scroll navigation not working for the table view ([6d0e031](https://github.com/Reaparr/Reaparr/commit/6d0e03154666d09dafd8f92bbc4bf38b286c4711))
* **Web-UI:** Fixed the sorting icons in the media table view ([22596d6](https://github.com/Reaparr/Reaparr/commit/22596d68a52452732cdd627b812f868f5980f5b2))
* **WebAPI:** Keep download move queue advancing ([d53e5cb](https://github.com/Reaparr/Reaparr/commit/d53e5cb75d742d50b8a1ca6fe0cc777f78bf7d73))
* **WebAPI:** Possible bug fix for DownloadTask getting stuck on DownloadFinished ([d9c50fd](https://github.com/Reaparr/Reaparr/commit/d9c50fd97fe3f6c6869d234c736974247d146d2c))
* **Web-UI:** Prevent media requests from freezing when rapidly switching libraries ([c2f1070](https://github.com/Reaparr/Reaparr/commit/c2f1070216872b01430f5f80fe83f2b1c143af44))
* **WebAPI:** Propagate CustomDestinationFolderPath through TV show download task hierarchy ([037e5d2](https://github.com/Reaparr/Reaparr/commit/037e5d2241a0a2b8bd62650dfe9883e01986c6b7))
* **Web-UI:** Refresh settings after Sonarr/Radarr integration configure to mark step 2 as done ([38a6782](https://github.com/Reaparr/Reaparr/commit/38a67823bc4613fc4d464c2307440f43610fc01e))
* **WebAPI:** Remove the limitations of 1 file that can be moved at the time, this would lead to a mess of unmoved finished tasks ([43452b0](https://github.com/Reaparr/Reaparr/commit/43452b033a82596b04578fae81ab7cbca38283d7))
* **Web-UI:** remove unused i18n key 'account-card.no-account-name' ([b1109a8](https://github.com/Reaparr/Reaparr/commit/b1109a85ecdd4c1ed59cbfcca97bc48f22903d60))
* **Web-UI:** Show error dialog when Plex token validation fails with invalid/expired token ([c22e908](https://github.com/Reaparr/Reaparr/commit/c22e9080586d540a82c426b211e86eca1b48559a)), closes [#531](https://github.com/Reaparr/Reaparr/issues/531)
* **Web-UI:** Validate username and password before allowing credential updates ([75bcb34](https://github.com/Reaparr/Reaparr/commit/75bcb34b05c140b869ec986e0439ddb0f5e4d0d9))


### Features

* **WebAPI:** Add clear configuration endpoints for Radarr and Sonarr integrations ([801a873](https://github.com/Reaparr/Reaparr/commit/801a873537b804de191aed614461b61713ac4587))
* **Web-UI:** Add FAQ link to username help text in account dialog ([c6a27c8](https://github.com/Reaparr/Reaparr/commit/c6a27c8b79574db366a9bdf3066228160fad66a9))
* **Web-UI:** Add option to mask Plex account names under Settings => General => Mask Account Names ([e4d8f3d](https://github.com/Reaparr/Reaparr/commit/e4d8f3dad2ecebd2a7090cdc18d63b4a06bbb774))
* **WebAPI:** Add request cancellation middleware to suppress client-aborted exceptions ([2abd96f](https://github.com/Reaparr/Reaparr/commit/2abd96f99bb9ba326f2535a8e3ed18ea1ea27908))
* **WebAPI:** Add Reset method to settings modules via IBaseSettingsModule static abstract interface ([6c2526d](https://github.com/Reaparr/Reaparr/commit/6c2526d4b69547f4a36384b05f847f5ee6244df7))
* **Web-UI:** Add sorting functionality to media poster overview ([87f57ed](https://github.com/Reaparr/Reaparr/commit/87f57ed3d1db4f2822efe203aa0615caac9517d5))
* **Web-UI:** Add titles for Sonarr and Radarr integrations title header in multiple languages ([67d46d6](https://github.com/Reaparr/Reaparr/commit/67d46d6b37b1903fd56da6bcda41754c7d0d8cae))
* **Web-UI:** Added a background animation toggle button to the setup page to quickly disable the animated background ([f7a8117](https://github.com/Reaparr/Reaparr/commit/f7a8117516d8f78e4599b6cbf0ac166efbfb862f))
* **Web-UI:** Added a clear config button to the Sonarr and Radarr integration settings page ([0265e13](https://github.com/Reaparr/Reaparr/commit/0265e13ecb6d9cc21a369ff41ff1c5ab05c4425b))
* **Web-UI:** Added a cool effect to the active item in the Library list to show which one is selected now ([d236c6e](https://github.com/Reaparr/Reaparr/commit/d236c6e671e547f5cf64aa3c747d981d87add8b9))
* **WebAPI:** Added a maskAccountNames toggle to the Reaparr settings file ([90053aa](https://github.com/Reaparr/Reaparr/commit/90053aad4526d5b36658ed9a469d1333d15f2b19))
* **WebAPI:** Added a maskAccountNames toggle to the Reaparr settings… ([#520](https://github.com/Reaparr/Reaparr/issues/520)) ([4361839](https://github.com/Reaparr/Reaparr/commit/43618393551c9e08b07c4ad687020485ffada2ba))
* **Web-UI:** Added an info alert under the "Unhide Plex Servers" section when no servers are hidden yet ([8b73bf4](https://github.com/Reaparr/Reaparr/commit/8b73bf4275e200a6fca9f034bbd5cb227ec703b1))
* **WebAPI:** Added an optional stream downloader method which will automatically attempt to download a file when direct file download fails ([5ae2728](https://github.com/Reaparr/Reaparr/commit/5ae272811b55db26227237fba778763e6c362b7a))
* **Web-UI:** Added cancel button to the MediaOverview screen when refreshing ([2d94b82](https://github.com/Reaparr/Reaparr/commit/2d94b823d80e52b692f78152cca3c5b2cb55291e))
* **Web-UI:** Added options under Settings => Advanced => Network and Reverse Proxy to set up Reaparr behind a reverse proxy ([c716df2](https://github.com/Reaparr/Reaparr/commit/c716df253a6967305a9b08ba1c8180efc0877771))
* **WebAPI:** Added reverse proxy settings to the settings storage ([5e4b86b](https://github.com/Reaparr/Reaparr/commit/5e4b86b92f4b36b076e0f04abc36967ea388af81))
* **Web-UI:** Added the sorting to the main media view on the homepage and some cleanup ([7ca7fad](https://github.com/Reaparr/Reaparr/commit/7ca7fad966788077641a811883cc428e76fc5fee))
* **Web-UI:** Converted the MediaTable with just rows to a new table framework ([378efff](https://github.com/Reaparr/Reaparr/commit/378efff9783ccc877e4078b5b40c85e2bc14b326))
* **WebAPI:** Implement DashMpdCliWrapper for MPEG-DASH media downloads ([a3e555d](https://github.com/Reaparr/Reaparr/commit/a3e555d77f24d3ab792320dde91d7eae315e59b0))
* **Web-UI:** Improved the letter navigation on the poster overview page to change depending on what sorting you're using ([86cdc16](https://github.com/Reaparr/Reaparr/commit/86cdc160f565b7c6c1478a21bef94912dd93357b))
* **Web-UI:** Improved the media sync display with more progress bars ([edf1c58](https://github.com/Reaparr/Reaparr/commit/edf1c58a35c7b16ded613c03d0457888d8ba4849))
* **Web-UI:** Moved the MaskServerNames and MaskLibraryNames settings to the UI => General page ([2ea8059](https://github.com/Reaparr/Reaparr/commit/2ea80595cf257e23b7d17b6cda6b819d2d3b01ff))
* **WebAPI:** Support SEQ logging container for an external loggin source ([9e3f23a](https://github.com/Reaparr/Reaparr/commit/9e3f23aad1c9824ef7e2f18d5087cb98c9dbbdbb))
* **WebAPI:** The LibrarySync process can now be cancelled from the MediaOverview refresh screen ([5ef3dee](https://github.com/Reaparr/Reaparr/commit/5ef3dee4fd3ecffbe86f8ee61d493914a2183dac))


### Performance Improvements

* **Web-UI:** Massive performance improvement on rendering the media posters in the media overview. This is especially noticeable on the homepage! ([5c21b3a](https://github.com/Reaparr/Reaparr/commit/5c21b3ad915c29aec62214685f211ad9d83d7047))
* **WebAPI:** Remove PlexToken from Media DTOs, this should save some bandwith and make navigating media faster ([924246b](https://github.com/Reaparr/Reaparr/commit/924246beb2bd75e1eecf95fd67ea070366ac7d8d))

# [0.36.0-dev.7](https://github.com/Reaparr/Reaparr/compare/v0.36.0-dev.6...v0.36.0-dev.7) (2026-02-24)


### Bug Fixes

* **WebAPI:** Align qBittorrent download client integration ([9e14ac8](https://github.com/Reaparr/Reaparr/commit/9e14ac891f28ce2efc0eb6c70dfff3e64db274e8))
* **WebAPI:** Align qBittorrent v2 polling payloads ([87e5404](https://github.com/Reaparr/Reaparr/commit/87e54041b4aa97a0508500c3acb25a7685d2070c))
* **WebAPI:** Delete download tasks after torrent delete ([23dffc3](https://github.com/Reaparr/Reaparr/commit/23dffc3786215b70d5d4cadaba277fe2b13d6734))
* **WebAPI:** Ensured the Sonarr/Radarr setup integration uses the ReverseProxy settings and works when Reaparr is behind a reverse proxy ([6e6e287](https://github.com/Reaparr/Reaparr/commit/6e6e2873cd11c664537db152c1f3c94b4645b0f0))
* **WebAPI:** Fixed an annoying issue where DownloadTasks would stay stuck on DownloadFinished, now Reaparr will correct itself and finish moving everything ([dbe116a](https://github.com/Reaparr/Reaparr/commit/dbe116a0d85d039cfbd63bbd1a795157731c0c40))
* **WebAPI:** Fixed an annoying issue where Sonarr/Radarr would hold onto an expired cookie which meant it couldn't connect, now it will refresh automatically on expired authentication ([5201c41](https://github.com/Reaparr/Reaparr/commit/5201c414fc814262a2cff1ddc5fd7573178dfd51))
* **WebAPI:** Fixed an issue where the hoster domainname of Reaparr was not forwarder correctly when setting up Sonarr/Radarr ([d0a588b](https://github.com/Reaparr/Reaparr/commit/d0a588bf1fbd49278a252a6ca259c4a50bd04d4f))
* **WebAPI:** Fixed downloads through Sonarr/Radarr not kept in the downloads folder ([eb013e7](https://github.com/Reaparr/Reaparr/commit/eb013e7ec9894c8480394de99755957476a01ba1))
* **WebAPI:** Fixed incorrect download urls being generated for Radarr/Sonarr, missing the DownloadTorrent path ([4c1818c](https://github.com/Reaparr/Reaparr/commit/4c1818c980d616e726e64bc2fd43618ed267ff2c))
* **WebAPI:** Fixed Sonarr/Radarr not being able to delete or remove a downloadtask in progress ([807c56e](https://github.com/Reaparr/Reaparr/commit/807c56e0d167f598af50a867b7075907b30f8c30))
* **WebAPI:** Fixed the indexer returning results from offline servers, this is now always only online servers ([3e204f8](https://github.com/Reaparr/Reaparr/commit/3e204f8112e857e82b4b3bc3fbaf8ba964e99a44))
* **WebAPI:** Fixed the missing intermediate download path when sending progress to Sonarr/Radarr, and corrected the percentage count ([0ae4b04](https://github.com/Reaparr/Reaparr/commit/0ae4b04395094c507e32894fef1deced9577a077))
* **WebAPI:** Keep download move queue advancing ([d53e5cb](https://github.com/Reaparr/Reaparr/commit/d53e5cb75d742d50b8a1ca6fe0cc777f78bf7d73))


### Features

* **Web-UI:** Added options under Settings => Advanced => Network and Reverse Proxy to set up Reaparr behind a reverse proxy ([c716df2](https://github.com/Reaparr/Reaparr/commit/c716df253a6967305a9b08ba1c8180efc0877771))
* **WebAPI:** Added reverse proxy settings to the settings storage ([5e4b86b](https://github.com/Reaparr/Reaparr/commit/5e4b86b92f4b36b076e0f04abc36967ea388af81))

# [0.36.0-dev.6](https://github.com/Reaparr/Reaparr/compare/v0.36.0-dev.5...v0.36.0-dev.6) (2026-02-23)


### Bug Fixes

* **WebAPI:** Fix concurrent DbContext threading issue in DownloadClientAuthenticationPreProcessor ([ec44af6](https://github.com/Reaparr/Reaparr/commit/ec44af63fd94500ede344d144dd3ecc9d1209b94))
* **Tests:** Fix flaky SQLite in-memory database teardown in BaseUnitTest ([fe91cc2](https://github.com/Reaparr/Reaparr/commit/fe91cc20053e8fa641ec0eef9b720ffc59b679ea))
* **WebAPI:** Fix SingleOrDefault exception when OR query matches multiple media data rows ([69caa82](https://github.com/Reaparr/Reaparr/commit/69caa8215faa8bb4538f2b6be0113dead8932bcb))
* **WebAPI:** Fixed Reaparr not being able to set the DownloadClient in Sonarr and Radarr ([ab53a06](https://github.com/Reaparr/Reaparr/commit/ab53a06cc15551992719284ec4050874165b6679))
* **Web-UI:** Refresh settings after Sonarr/Radarr integration configure to mark step 2 as done ([38a6782](https://github.com/Reaparr/Reaparr/commit/38a67823bc4613fc4d464c2307440f43610fc01e))
* **WebAPI:** Remove the limitations of 1 file that can be moved at the time, this would lead to a mess of unmoved finished tasks ([43452b0](https://github.com/Reaparr/Reaparr/commit/43452b033a82596b04578fae81ab7cbca38283d7))


### Features

* **WebAPI:** Support SEQ logging container for an external loggin source ([9e3f23a](https://github.com/Reaparr/Reaparr/commit/9e3f23aad1c9824ef7e2f18d5087cb98c9dbbdbb))

# [0.36.0-dev.5](https://github.com/Reaparr/Reaparr/compare/v0.36.0-dev.4...v0.36.0-dev.5) (2026-02-22)


### Bug Fixes

* **BackgroundJobs:** Dispatch CheckQueuedPlexLibraryToSyncCommand when server is offline ([f57ad23](https://github.com/Reaparr/Reaparr/commit/f57ad2391bec3f092af9c183598df336d1e7c9eb))
* **Application:** Fix flaky DownloadWorker retry test due to Polly backoff accumulation ([d16bf1d](https://github.com/Reaparr/Reaparr/commit/d16bf1d2612911dae6e4ff2e78b2a6d78bfb4573))
* **WebAPI:** Fix O(n×m) hang in ToHashKeyDictionary during library sync ([#533](https://github.com/Reaparr/Reaparr/issues/533)) ([76687fc](https://github.com/Reaparr/Reaparr/commit/76687fce3d12bb1c464963b78e207eb61aa0057d))
* **WebAPI:** Fix O(n×m) hang in ToHashKeyDictionary during library sync ([87b6904](https://github.com/Reaparr/Reaparr/commit/87b6904c389a7c7f8f77be7225bbf09122693d73))


### Features

* **Web-UI:** Added cancel button to the MediaOverview screen when refreshing ([2d94b82](https://github.com/Reaparr/Reaparr/commit/2d94b823d80e52b692f78152cca3c5b2cb55291e))
* **WebAPI:** The LibrarySync process can now be cancelled from the MediaOverview refresh screen ([5ef3dee](https://github.com/Reaparr/Reaparr/commit/5ef3dee4fd3ecffbe86f8ee61d493914a2183dac))

# [0.36.0-dev.4](https://github.com/Reaparr/Reaparr/compare/v0.36.0-dev.3...v0.36.0-dev.4) (2026-02-21)


### Bug Fixes

* **WebAPI:** Allow retrying stuck DownloadFinished and MoveError tasks via Start action ([9ed9977](https://github.com/Reaparr/Reaparr/commit/9ed9977e6c5f58d9b01a9634894f034c9a2a3cd7))
* **Web-UI:** Fix useI18n called in invalid composition context in MediaOverviewStore ([e756260](https://github.com/Reaparr/Reaparr/commit/e756260643a6249879f4d3d07b732b5887d976eb))
* **Web-UI:** Fixed a bug where the scroll index was incorrect for alternatives sorts such as year, updatedAt etc ([525ce3e](https://github.com/Reaparr/Reaparr/commit/525ce3e1a4fb6dcef6db706c4723a6ac0c9cf810))
* **Web-UI:** Fixed a bug where the scroll index was incorrect size ([354de4a](https://github.com/Reaparr/Reaparr/commit/354de4a5de790dff4b428520003097f454cfd409))
* **Web-UI:** Fixed an issue where the Posters would not be centered on the screen depending on the window size ([36f0e5b](https://github.com/Reaparr/Reaparr/commit/36f0e5b2db045fb9272f5b4e281bd40c24d697b0))
* **WebAPI:** Fixed an issue where the syncing of a huge Plex library 100.000+ movies would hang and silently crash ([4bb1d47](https://github.com/Reaparr/Reaparr/commit/4bb1d4734a0e36b760cc2e4081d8e07eec72dedb))
* **Web-UI:** Fixed the poster table not rendering when there are more than 250.000 posters being loaded ([3c451b1](https://github.com/Reaparr/Reaparr/commit/3c451b1bac4d19f739b5248e8ebbdcaee96370dd))
* **Web-UI:** Fixed the scroll navigation not working for the table view ([6d0e031](https://github.com/Reaparr/Reaparr/commit/6d0e03154666d09dafd8f92bbc4bf38b286c4711))
* **Web-UI:** Fixed the sorting icons in the media table view ([22596d6](https://github.com/Reaparr/Reaparr/commit/22596d68a52452732cdd627b812f868f5980f5b2))
* **WebAPI:** Possible bug fix for DownloadTask getting stuck on DownloadFinished ([d9c50fd](https://github.com/Reaparr/Reaparr/commit/d9c50fd97fe3f6c6869d234c736974247d146d2c))
* **Web-UI:** Prevent media requests from freezing when rapidly switching libraries ([c2f1070](https://github.com/Reaparr/Reaparr/commit/c2f1070216872b01430f5f80fe83f2b1c143af44))
* **WebAPI:** Propagate CustomDestinationFolderPath through TV show download task hierarchy ([037e5d2](https://github.com/Reaparr/Reaparr/commit/037e5d2241a0a2b8bd62650dfe9883e01986c6b7))
* **Web-UI:** Show error dialog when Plex token validation fails with invalid/expired token ([c22e908](https://github.com/Reaparr/Reaparr/commit/c22e9080586d540a82c426b211e86eca1b48559a)), closes [#531](https://github.com/Reaparr/Reaparr/issues/531)


### Features

* **WebAPI:** Add request cancellation middleware to suppress client-aborted exceptions ([2abd96f](https://github.com/Reaparr/Reaparr/commit/2abd96f99bb9ba326f2535a8e3ed18ea1ea27908))
* **Web-UI:** Added a cool effect to the active item in the Library list to show which one is selected now ([d236c6e](https://github.com/Reaparr/Reaparr/commit/d236c6e671e547f5cf64aa3c747d981d87add8b9))
* **Web-UI:** Converted the MediaTable with just rows to a new table framework ([378efff](https://github.com/Reaparr/Reaparr/commit/378efff9783ccc877e4078b5b40c85e2bc14b326))


### Performance Improvements

* **Web-UI:** Massive performance improvement on rendering the media posters in the media overview. This is especially noticeable on the homepage! ([5c21b3a](https://github.com/Reaparr/Reaparr/commit/5c21b3ad915c29aec62214685f211ad9d83d7047))

# [0.36.0-dev.3](https://github.com/Reaparr/Reaparr/compare/v0.36.0-dev.2...v0.36.0-dev.3) (2026-02-19)


### Bug Fixes

* **Web-UI:** Adjust help row label white-space property ([f11e062](https://github.com/Reaparr/Reaparr/commit/f11e06206adbd397219430c6a257dcc6241ebc08))
* **Web-UI:** fix gap below poster image wrapper when fallback is shown ([d45533e](https://github.com/Reaparr/Reaparr/commit/d45533e63d9f9b9d4f207148e4f131b9d25524bb))
* **Web-UI:** remove unused i18n key 'account-card.no-account-name' ([b1109a8](https://github.com/Reaparr/Reaparr/commit/b1109a85ecdd4c1ed59cbfcca97bc48f22903d60))


### Features

* **Web-UI:** Add FAQ link to username help text in account dialog ([c6a27c8](https://github.com/Reaparr/Reaparr/commit/c6a27c8b79574db366a9bdf3066228160fad66a9))
* **Web-UI:** Add option to mask Plex account names under Settings => General => Mask Account Names ([e4d8f3d](https://github.com/Reaparr/Reaparr/commit/e4d8f3dad2ecebd2a7090cdc18d63b4a06bbb774))
* **Web-UI:** Add titles for Sonarr and Radarr integrations title header in multiple languages ([67d46d6](https://github.com/Reaparr/Reaparr/commit/67d46d6b37b1903fd56da6bcda41754c7d0d8cae))
* **WebAPI:** Added a maskAccountNames toggle to the Reaparr settings file ([90053aa](https://github.com/Reaparr/Reaparr/commit/90053aad4526d5b36658ed9a469d1333d15f2b19))
* **WebAPI:** Added a maskAccountNames toggle to the Reaparr settings… ([#520](https://github.com/Reaparr/Reaparr/issues/520)) ([4361839](https://github.com/Reaparr/Reaparr/commit/43618393551c9e08b07c4ad687020485ffada2ba))

# [0.36.0-dev.2](https://github.com/Reaparr/Reaparr/compare/v0.36.0-dev.1...v0.36.0-dev.2) (2026-02-14)


### Bug Fixes

* **WebAPI:** Await SignalR progress callbacks to prevent dropped notifications during library sync ([772dc39](https://github.com/Reaparr/Reaparr/commit/772dc3986921ced94093a8eacd8dc4fe79a47465))
* **Web-UI:** Correct order of title and text in Radarr and Sonarr connection help rows ([0e4bb9b](https://github.com/Reaparr/Reaparr/commit/0e4bb9bcfe4269f89ea37f1a83f9bf96e3daba8f))
* **Web-UI:** Fix getIsSorted returning true for NoSort state and add mediaOverviewStore unit tests ([7028ca4](https://github.com/Reaparr/Reaparr/commit/7028ca4f433a42fe7d219405b4e41bf213aff4f7))
* **Web-UI:** Fixed an visual issue where in Brave/Microsoft Edge the download speed limit and download table would be white instead of the correct color. Also improved the checkboxes on the download table ([f8a3da1](https://github.com/Reaparr/Reaparr/commit/f8a3da1caf4cc41562874f7106b4b29be4a0d6c1))
* **WebAPI:** Fixed dupplicate changelog description in Discord notifications ([d2a9e71](https://github.com/Reaparr/Reaparr/commit/d2a9e71d0baf051724d886b14d1a543330dc9348))
* **Web-UI:** Fixed the login screen flashing for a split second after logging in, now the transition is smooth ([ed164e4](https://github.com/Reaparr/Reaparr/commit/ed164e4ee0a4a84b8e5322d15d70ac91f9f298f3))
* **Web-UI:** Fixed the mask server name and mask library names settings not working ([46dc2a2](https://github.com/Reaparr/Reaparr/commit/46dc2a2d117543edce08ff850872cade0158426a))
* **Web-UI:** Validate username and password before allowing credential updates ([75bcb34](https://github.com/Reaparr/Reaparr/commit/75bcb34b05c140b869ec986e0439ddb0f5e4d0d9))


### Features

* **WebAPI:** Add clear configuration endpoints for Radarr and Sonarr integrations ([801a873](https://github.com/Reaparr/Reaparr/commit/801a873537b804de191aed614461b61713ac4587))
* **WebAPI:** Add Reset method to settings modules via IBaseSettingsModule static abstract interface ([6c2526d](https://github.com/Reaparr/Reaparr/commit/6c2526d4b69547f4a36384b05f847f5ee6244df7))
* **Web-UI:** Add sorting functionality to media poster overview ([87f57ed](https://github.com/Reaparr/Reaparr/commit/87f57ed3d1db4f2822efe203aa0615caac9517d5))
* **Web-UI:** Added a background animation toggle button to the setup page to quickly disable the animated background ([f7a8117](https://github.com/Reaparr/Reaparr/commit/f7a8117516d8f78e4599b6cbf0ac166efbfb862f))
* **Web-UI:** Added a clear config button to the Sonarr and Radarr integration settings page ([0265e13](https://github.com/Reaparr/Reaparr/commit/0265e13ecb6d9cc21a369ff41ff1c5ab05c4425b))
* **Web-UI:** Added an info alert under the "Unhide Plex Servers" section when no servers are hidden yet ([8b73bf4](https://github.com/Reaparr/Reaparr/commit/8b73bf4275e200a6fca9f034bbd5cb227ec703b1))
* **Web-UI:** Added the sorting to the main media view on the homepage and some cleanup ([7ca7fad](https://github.com/Reaparr/Reaparr/commit/7ca7fad966788077641a811883cc428e76fc5fee))
* **Web-UI:** Improved the letter navigation on the poster overview page to change depending on what sorting you're using ([86cdc16](https://github.com/Reaparr/Reaparr/commit/86cdc160f565b7c6c1478a21bef94912dd93357b))
* **Web-UI:** Improved the media sync display with more progress bars ([edf1c58](https://github.com/Reaparr/Reaparr/commit/edf1c58a35c7b16ded613c03d0457888d8ba4849))
* **Web-UI:** Moved the MaskServerNames and MaskLibraryNames settings to the UI => General page ([2ea8059](https://github.com/Reaparr/Reaparr/commit/2ea80595cf257e23b7d17b6cda6b819d2d3b01ff))


### Performance Improvements

* **WebAPI:** Remove PlexToken from Media DTOs, this should save some bandwith and make navigating media faster ([924246b](https://github.com/Reaparr/Reaparr/commit/924246beb2bd75e1eecf95fd67ea070366ac7d8d))

# [0.36.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.35.1-dev.1...v0.36.0-dev.1) (2026-02-11)


### Features

* **WebAPI:** Added an optional stream downloader method which will automatically attempt to download a file when direct file download fails ([5ae2728](https://github.com/Reaparr/Reaparr/commit/5ae272811b55db26227237fba778763e6c362b7a))
* **WebAPI:** Implement DashMpdCliWrapper for MPEG-DASH media downloads ([a3e555d](https://github.com/Reaparr/Reaparr/commit/a3e555d77f24d3ab792320dde91d7eae315e59b0))

## [0.35.1-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.35.0...v0.35.1-dev.1) (2026-01-24)


### Bug Fixes

* **WebAPI:** Add download parameter to download URL, this might in some cases fix an empty download response ([#516](https://github.com/Reaparr/Reaparr/issues/516)) ([1eb56b9](https://github.com/Reaparr/Reaparr/commit/1eb56b902d3ac8b1a1c5692daebd49c5dfdb1059))
* **WebAPI:** Add download parameter to download URL, this might in some cases fix an empty download response ([73d4d80](https://github.com/Reaparr/Reaparr/commit/73d4d803e40e8045131ed24389ac02d62c3ba5ed))

# [0.35.0](https://github.com/Reaparr/Reaparr/compare/v0.34.0...v0.35.0) (2026-01-20)


### Bug Fixes

* **WebAPI:** Add timeout protection to prevent indefinite blocking on pause operations ([0b24bbf](https://github.com/Reaparr/Reaparr/commit/0b24bbf39ebb5972f3f55bea40c8087aaeba1d69))
* **WebAPI:** Added a temporary fix for validating an account token, i… ([#500](https://github.com/Reaparr/Reaparr/issues/500)) ([c22efe1](https://github.com/Reaparr/Reaparr/commit/c22efe1dda7aff2813140a9ba235d4133f4cb973))
* **WebAPI:** Added a temporary fix for validating an account token, it requires a larger Plex API SDK update ([afb6778](https://github.com/Reaparr/Reaparr/commit/afb6778f2a86570871a429be87ac201c39299843))
* **WebAPI:** Avoid failing when cleanup directory has files ([06d1820](https://github.com/Reaparr/Reaparr/commit/06d1820a06d1baca3a4b8e4aff7e5779a67920db))
* **Web-UI:** Disable the test connection button if the input fields are invalid ([e111548](https://github.com/Reaparr/Reaparr/commit/e111548521332b7b9bc22dfb0db2bff0bc7d9d77))
* **deps:** downgrade [@vueuse](https://github.com/vueuse) packages to version 13.x ([9e0c95a](https://github.com/Reaparr/Reaparr/commit/9e0c95a9227a9c5471cc6c3adf9861d27ca1dd97))
* **Web-UI:** Fix flashy UI changes when refreshing a library ([3c5ea7b](https://github.com/Reaparr/Reaparr/commit/3c5ea7bbe25682ef03b34b0384806d89ecae6d1a))
* **WebAPI:** Fix threading issues with the dbcontext in handlers ([372b922](https://github.com/Reaparr/Reaparr/commit/372b92241c3d52419531ad81fdd6c4ce411a8478))
* **WebAPI:** Fixed a bug where an auth token would validate but return a 400 bad request ([0b24793](https://github.com/Reaparr/Reaparr/commit/0b247932c3fc961cadc2960afedfddab9a77b976))
* **WebAPI:** Fixed an exception where during the progres update of a file transfer it would crash due to multiple threads using a DbContext ([e54a27f](https://github.com/Reaparr/Reaparr/commit/e54a27f78ad2e0b20e23e022cf62a523a6356054))
* **Web-UI:** Fixed an issue where logging out would redirect to the setup page ([ce3423a](https://github.com/Reaparr/Reaparr/commit/ce3423adbb706f4dca9ee09c66f72e71f34309bf))
* **Web-UI:** Fixed an issue where some alerts had missing colors ([19b9850](https://github.com/Reaparr/Reaparr/commit/19b9850c5c70cef6ac03e4765d7243b7ebace411))
* **WebAPI:** Fixed an issue where the library sync progress would go above 100% ([df213b8](https://github.com/Reaparr/Reaparr/commit/df213b8302e960c8934eb688d9db877f55e268b4))
* **Web-UI:** Fixed an issue where the poster image title would go out of bounds when to long ([1c99c16](https://github.com/Reaparr/Reaparr/commit/1c99c16282f799012f77b6040e41ba410f19c8b7))
* **Web-UI:** Fixed an issue where the poster image would not show the fallback when loading fails ([e45393d](https://github.com/Reaparr/Reaparr/commit/e45393ddd57de0e20643de6b7d6a416f42fdc64b))
* **Web-UI:** Fixed an issue where the poster image would repeat after scrolling far enough on the wrong titles ([5170a9e](https://github.com/Reaparr/Reaparr/commit/5170a9eb3bf8b0c0fef04431cea9588d25f44abc))
* **Web-UI:** Fixed an issue where you could not save a Plex account by using a token ([af1aa56](https://github.com/Reaparr/Reaparr/commit/af1aa563ec169740a183700c4cde926a651c70b8))
* **WebAPI:** Fixed crash issues due to incorrect multi-threaded use of the dbcontext ([82727ab](https://github.com/Reaparr/Reaparr/commit/82727ab7a5656488b05e66cf7b7bbde1e1b17798))
* **Web-UI:** Fixed the confirmation button on the delete account dialog not showing the loading icon when it's busy ([ec9ed9f](https://github.com/Reaparr/Reaparr/commit/ec9ed9f3e94cb8063db80d906cde88f6fc76a37f))
* **WebAPI:** Fixed the discord message containing the changelog be du… ([#515](https://github.com/Reaparr/Reaparr/issues/515)) ([c78475f](https://github.com/Reaparr/Reaparr/commit/c78475fca28366e4eb1d1f40254f443fe5bfe669))
* **WebAPI:** Fixed the discord message containing the changelog be dupplicated ([a0f1a0f](https://github.com/Reaparr/Reaparr/commit/a0f1a0fa1ecec75063c47de2e9ffb34bcd01dacb))
* **WebAPI:** Fixed the SyncServerMedia command not working to sync all media with a server ([2f624f4](https://github.com/Reaparr/Reaparr/commit/2f624f411382c9d160d4705d80bc662e3d486b8c))
* **WebAPI:** Improve error handling for Plex thumbnail fetching ([2b6b677](https://github.com/Reaparr/Reaparr/commit/2b6b677c190e3c199d5ade79a1953b127117c869))
* **WebAPI:** Increase HTTP client timeout for thumbnail image requests ([e70bfe3](https://github.com/Reaparr/Reaparr/commit/e70bfe3e2703938a630bcc5cf4a5d6504d5eb33b))
* **Web-UI:** Open on the correct auth tab and disable switching in edit mode in the Account Dialog ([81950ab](https://github.com/Reaparr/Reaparr/commit/81950abb2e86a324377e568bb3155869b0a4b2fc))
* **WebAPI:** Possible fix for downloads getting stuck and not progressing due to race conditions ([ee9ab02](https://github.com/Reaparr/Reaparr/commit/ee9ab02f25668eb5972806f5bb0233bc443df13a))
* **WebAPI:** Remove duplicate changelog entries ([c3e6551](https://github.com/Reaparr/Reaparr/commit/c3e6551547edb35bf889459a4f9938f6cd8063ca))
* **WebAPI:** Remove USER directive to fix s6-overlay ARM startup error ([b5f3ce1](https://github.com/Reaparr/Reaparr/commit/b5f3ce1eec1f25d0273ee46f4e7f52e56624634b))
* **WebAPI:** resolve memory leak in download client disposal ([a99cdae](https://github.com/Reaparr/Reaparr/commit/a99cdae13f5669e4b7dbc31a44199c119cfe87cf))
* **WebAPI:** resolve SQLite ConnectionError[20004] during concurrent database access ([eb916e2](https://github.com/Reaparr/Reaparr/commit/eb916e220b01cb48700227a4171ae9a6c98fb673))
* **WebAPI:** use split queries to prevent cartesian explosion in collection includes ([d859772](https://github.com/Reaparr/Reaparr/commit/d8597721ff1c2bbb7286979654262ccaa6a2f0de))


### Features

* **WebAPI:** add dev prerelease support with semantic-release ([bb9b9ed](https://github.com/Reaparr/Reaparr/commit/bb9b9edc93a0a1786eb9020a7dbea4134a322a81))
* **WebAPI:** Add media filename validation extension methods to ensure Sonarr/Radarr can parse filenames correctly ([649420f](https://github.com/Reaparr/Reaparr/commit/649420f8fb5b66d15ce58fbac9865e62a34ee689))
* **Web-UI:** Add Radarr integration setup and connection features ([014ef2d](https://github.com/Reaparr/Reaparr/commit/014ef2d98e752696b24262787b2ef8262afad94d))
* **WebAPI:** Added apiKey authentication to the torznab indexer ([2ee560e](https://github.com/Reaparr/Reaparr/commit/2ee560e7d70b53ae25fcdcf6b403d8a1e7d458aa))
* **WebAPI:** Added changelog discord notification ([#508](https://github.com/Reaparr/Reaparr/issues/508)) ([1e0c69d](https://github.com/Reaparr/Reaparr/commit/1e0c69d61e1d856f2be2d2dfe31b722e91b6c723))
* **WebAPI:** Added changelog discord notification ([a73a0db](https://github.com/Reaparr/Reaparr/commit/a73a0db67db531af16c05f5adb02c4da34035f52))
* **Web-UI:** Added error handling when Sonarr/Radarr is not connectable ([26cc448](https://github.com/Reaparr/Reaparr/commit/26cc448c9f7ab7428be21dd3c0b1b57a6c403786))
* **WebAPI:** Added session based authentication to the Downloadclient that mimics QBittorrent ([904dfd1](https://github.com/Reaparr/Reaparr/commit/904dfd1ea92b57401f2f694a15051df1d20a06cc))
* **Web-UI:** Allow markdown to be rendered in the help dialog boxes to improve formatting and adding links ([b98b946](https://github.com/Reaparr/Reaparr/commit/b98b9464f607390e9dbfcad08a710423fe923582))
* **WebAPI:** ARM Support to auto build and publish in the pipeline ([377aed4](https://github.com/Reaparr/Reaparr/commit/377aed41e09989e0d8a18dda7cdbf7bec76b5391))
* **WebAPI:** Implement persistent auth session management for DownloadClient ([fba5e53](https://github.com/Reaparr/Reaparr/commit/fba5e5399637bc04984ddb0db8237bd842f3b5ae))
* **Web-UI:** Links in help text now open a new tab ([7309d2b](https://github.com/Reaparr/Reaparr/commit/7309d2bafff6bae4ac2d918e6f07cc2d7b375ff9))
* **Web-UI:** QOL: When executing Resync Server command, it will no close the dialog and open the correct sync dialog ([abd6703](https://github.com/Reaparr/Reaparr/commit/abd6703e378fb316c619a18e9e82f4f97f41e0dc))
* **Web-UI:** Removed the thick red bar around the media overview bar to a sleek small gray line to be consistent with the rest of the look ([5221d26](https://github.com/Reaparr/Reaparr/commit/5221d26cc028fa225d3974cba577f580ce705e2f))
* **Web-UI:** Sonarr can now be fully automatically configured from the integration page! ([e0da625](https://github.com/Reaparr/Reaparr/commit/e0da6252fcd4f3285ffb83311235210de1d1eb59))
* **WebAPI:** Upgrade target framework to net10.0 across projects ([85d0801](https://github.com/Reaparr/Reaparr/commit/85d0801aba97ad4095c7ff339e08464ea5666a09))


### Performance Improvements

* **WebAPI:** Add indexes for SearchTitle to enhance query performance ([9770486](https://github.com/Reaparr/Reaparr/commit/9770486ecd6ee15919a6b919de89b7d9357d9109))
* **WebAPI:** Add indexes to improve query performance for download tasks ([d5165d4](https://github.com/Reaparr/Reaparr/commit/d5165d4be584e17666a3a935c4639e1d0bdffce2))
* **Environment:** add IsDevelopmentEnvironment helper and enable sensitive data logging in dev/test ([03afac0](https://github.com/Reaparr/Reaparr/commit/03afac0c201a6276f5b7b0e59eee47589a35a472))
* **Web-UI:** Added an optimization of using the GPU when scrolling fast across media posters ([e62b641](https://github.com/Reaparr/Reaparr/commit/e62b641f0ebc4b91ddfd3b9c8029e917d0ffa0a4))
* **WebAPI:** Added more indexes to the database for heavy queries ([d3326c6](https://github.com/Reaparr/Reaparr/commit/d3326c60e4b9eb92f451decb8ed05c67d9923e45))
* **WebAPI:** Hugely improved the performance of loading thumbnail for media posters, this will make navigating much smoother ([3e86fdd](https://github.com/Reaparr/Reaparr/commit/3e86fdd602e03f423ee41073f2b0f7657e38efc4))
* **WebAPI:** Increased database query and storage performance by adding indexes and storing less at the same time ([7aa2559](https://github.com/Reaparr/Reaparr/commit/7aa2559f3176e20433a92c36b44b3fc457aae1ef))
* **WebAPI:** Major rewrite in the way movie and episode data is stored, which should save a lot of database filesize ([3f1c5e5](https://github.com/Reaparr/Reaparr/commit/3f1c5e5c7ae53b6a466c1f6776701dd56b8fdaa4))


### Reverts

* Revert "build(WebAPI): Revert last dev EF migrations" ([8f41e18](https://github.com/Reaparr/Reaparr/commit/8f41e181af2331a367d3d1429f68aaf887b71d7d))
* Revert "refactor(WebAPI): Add LibrarySyncJobQueue migration and update model snapshot" ([e4770d6](https://github.com/Reaparr/Reaparr/commit/e4770d6c4dbae582be9fc8ab62ee312fe096055f))

# [0.35.0-dev.5](https://github.com/Reaparr/Reaparr/compare/v0.35.0-dev.4...v0.35.0-dev.5) (2026-01-20)


### Bug Fixes

* **Web-UI:** Disable the test connection button if the input fields are invalid ([e111548](https://github.com/Reaparr/Reaparr/commit/e111548521332b7b9bc22dfb0db2bff0bc7d9d77))
* **Web-UI:** Fixed an issue where logging out would redirect to the setup page ([ce3423a](https://github.com/Reaparr/Reaparr/commit/ce3423adbb706f4dca9ee09c66f72e71f34309bf))
* **WebAPI:** Fixed the discord message containing the changelog be du… ([#515](https://github.com/Reaparr/Reaparr/issues/515)) ([c78475f](https://github.com/Reaparr/Reaparr/commit/c78475fca28366e4eb1d1f40254f443fe5bfe669))
* **WebAPI:** Fixed the discord message containing the changelog be dupplicated ([a0f1a0f](https://github.com/Reaparr/Reaparr/commit/a0f1a0fa1ecec75063c47de2e9ffb34bcd01dacb))
* **WebAPI:** Improve error handling for Plex thumbnail fetching ([2b6b677](https://github.com/Reaparr/Reaparr/commit/2b6b677c190e3c199d5ade79a1953b127117c869))
* **WebAPI:** Possible fix for downloads getting stuck and not progressing due to race conditions ([ee9ab02](https://github.com/Reaparr/Reaparr/commit/ee9ab02f25668eb5972806f5bb0233bc443df13a))
* **WebAPI:** Remove duplicate changelog entries ([c3e6551](https://github.com/Reaparr/Reaparr/commit/c3e6551547edb35bf889459a4f9938f6cd8063ca))


### Features

* **Web-UI:** Added error handling when Sonarr/Radarr is not connectable ([26cc448](https://github.com/Reaparr/Reaparr/commit/26cc448c9f7ab7428be21dd3c0b1b57a6c403786))

# [0.35.0-dev.4](https://github.com/Reaparr/Reaparr/compare/v0.35.0-dev.3...v0.35.0-dev.4) (2026-01-12)


### Bug Fixes

* **WebAPI:** Remove USER directive to fix s6-overlay ARM startup error ([b5f3ce1](https://github.com/Reaparr/Reaparr/commit/b5f3ce1eec1f25d0273ee46f4e7f52e56624634b))

# [0.35.0-dev.3](https://github.com/Reaparr/Reaparr/compare/v0.35.0-dev.2...v0.35.0-dev.3) (2026-01-11)


### Features

* **WebAPI:** ARM Support to auto build and publish in the pipeline ([377aed4](https://github.com/Reaparr/Reaparr/commit/377aed41e09989e0d8a18dda7cdbf7bec76b5391))

# [0.35.0-dev.2](https://github.com/Reaparr/Reaparr/compare/v0.35.0-dev.1...v0.35.0-dev.2) (2026-01-11)


### Bug Fixes

* **WebAPI:** Add timeout protection to prevent indefinite blocking on pause operations ([0b24bbf](https://github.com/Reaparr/Reaparr/commit/0b24bbf39ebb5972f3f55bea40c8087aaeba1d69))
* **WebAPI:** Avoid failing when cleanup directory has files ([06d1820](https://github.com/Reaparr/Reaparr/commit/06d1820a06d1baca3a4b8e4aff7e5779a67920db))
* **WebAPI:** Fixed the SyncServerMedia command not working to sync all media with a server ([2f624f4](https://github.com/Reaparr/Reaparr/commit/2f624f411382c9d160d4705d80bc662e3d486b8c))


### Features

* **WebAPI:** Add media filename validation extension methods to ensure Sonarr/Radarr can parse filenames correctly ([649420f](https://github.com/Reaparr/Reaparr/commit/649420f8fb5b66d15ce58fbac9865e62a34ee689))
* **WebAPI:** Upgrade target framework to net10.0 across projects ([85d0801](https://github.com/Reaparr/Reaparr/commit/85d0801aba97ad4095c7ff339e08464ea5666a09))


### Performance Improvements

* **WebAPI:** Add indexes for SearchTitle to enhance query performance ([9770486](https://github.com/Reaparr/Reaparr/commit/9770486ecd6ee15919a6b919de89b7d9357d9109))
* **WebAPI:** Add indexes to improve query performance for download tasks ([d5165d4](https://github.com/Reaparr/Reaparr/commit/d5165d4be584e17666a3a935c4639e1d0bdffce2))
* **WebAPI:** Added more indexes to the database for heavy queries ([d3326c6](https://github.com/Reaparr/Reaparr/commit/d3326c60e4b9eb92f451decb8ed05c67d9923e45))
* **WebAPI:** Increased database query and storage performance by adding indexes and storing less at the same time ([7aa2559](https://github.com/Reaparr/Reaparr/commit/7aa2559f3176e20433a92c36b44b3fc457aae1ef))
* **WebAPI:** Major rewrite in the way movie and episode data is stored, which should save a lot of database filesize ([3f1c5e5](https://github.com/Reaparr/Reaparr/commit/3f1c5e5c7ae53b6a466c1f6776701dd56b8fdaa4))


### Reverts

* Revert "build(WebAPI): Revert last dev EF migrations" ([8f41e18](https://github.com/Reaparr/Reaparr/commit/8f41e181af2331a367d3d1429f68aaf887b71d7d))

# [0.35.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.34.0...v0.35.0-dev.1) (2025-12-26)


### Bug Fixes

* **WebAPI:** Added a temporary fix for validating an account token, i… ([#500](https://github.com/Reaparr/Reaparr/issues/500)) ([c22efe1](https://github.com/Reaparr/Reaparr/commit/c22efe1dda7aff2813140a9ba235d4133f4cb973))
* **WebAPI:** Added a temporary fix for validating an account token, it requires a larger Plex API SDK update ([afb6778](https://github.com/Reaparr/Reaparr/commit/afb6778f2a86570871a429be87ac201c39299843))
* **deps:** downgrade [@vueuse](https://github.com/vueuse) packages to version 13.x ([9e0c95a](https://github.com/Reaparr/Reaparr/commit/9e0c95a9227a9c5471cc6c3adf9861d27ca1dd97))
* **Web-UI:** Fix flashy UI changes when refreshing a library ([3c5ea7b](https://github.com/Reaparr/Reaparr/commit/3c5ea7bbe25682ef03b34b0384806d89ecae6d1a))
* **WebAPI:** Fix threading issues with the dbcontext in handlers ([372b922](https://github.com/Reaparr/Reaparr/commit/372b92241c3d52419531ad81fdd6c4ce411a8478))
* **WebAPI:** Fixed a bug where an auth token would validate but return a 400 bad request ([0b24793](https://github.com/Reaparr/Reaparr/commit/0b247932c3fc961cadc2960afedfddab9a77b976))
* **WebAPI:** Fixed an exception where during the progres update of a file transfer it would crash due to multiple threads using a DbContext ([e54a27f](https://github.com/Reaparr/Reaparr/commit/e54a27f78ad2e0b20e23e022cf62a523a6356054))
* **Web-UI:** Fixed an issue where some alerts had missing colors ([19b9850](https://github.com/Reaparr/Reaparr/commit/19b9850c5c70cef6ac03e4765d7243b7ebace411))
* **WebAPI:** Fixed an issue where the library sync progress would go above 100% ([df213b8](https://github.com/Reaparr/Reaparr/commit/df213b8302e960c8934eb688d9db877f55e268b4))
* **Web-UI:** Fixed an issue where the poster image title would go out of bounds when to long ([1c99c16](https://github.com/Reaparr/Reaparr/commit/1c99c16282f799012f77b6040e41ba410f19c8b7))
* **Web-UI:** Fixed an issue where the poster image would not show the fallback when loading fails ([e45393d](https://github.com/Reaparr/Reaparr/commit/e45393ddd57de0e20643de6b7d6a416f42fdc64b))
* **Web-UI:** Fixed an issue where the poster image would repeat after scrolling far enough on the wrong titles ([5170a9e](https://github.com/Reaparr/Reaparr/commit/5170a9eb3bf8b0c0fef04431cea9588d25f44abc))
* **Web-UI:** Fixed an issue where you could not save a Plex account by using a token ([af1aa56](https://github.com/Reaparr/Reaparr/commit/af1aa563ec169740a183700c4cde926a651c70b8))
* **WebAPI:** Fixed crash issues due to incorrect multi-threaded use of the dbcontext ([82727ab](https://github.com/Reaparr/Reaparr/commit/82727ab7a5656488b05e66cf7b7bbde1e1b17798))
* **Web-UI:** Fixed the confirmation button on the delete account dialog not showing the loading icon when it's busy ([ec9ed9f](https://github.com/Reaparr/Reaparr/commit/ec9ed9f3e94cb8063db80d906cde88f6fc76a37f))
* **WebAPI:** Increase HTTP client timeout for thumbnail image requests ([e70bfe3](https://github.com/Reaparr/Reaparr/commit/e70bfe3e2703938a630bcc5cf4a5d6504d5eb33b))
* **Web-UI:** Open on the correct auth tab and disable switching in edit mode in the Account Dialog ([81950ab](https://github.com/Reaparr/Reaparr/commit/81950abb2e86a324377e568bb3155869b0a4b2fc))
* **WebAPI:** resolve memory leak in download client disposal ([a99cdae](https://github.com/Reaparr/Reaparr/commit/a99cdae13f5669e4b7dbc31a44199c119cfe87cf))
* **WebAPI:** resolve SQLite ConnectionError[20004] during concurrent database access ([eb916e2](https://github.com/Reaparr/Reaparr/commit/eb916e220b01cb48700227a4171ae9a6c98fb673))
* **WebAPI:** use split queries to prevent cartesian explosion in collection includes ([d859772](https://github.com/Reaparr/Reaparr/commit/d8597721ff1c2bbb7286979654262ccaa6a2f0de))


### Features

* **WebAPI:** add dev prerelease support with semantic-release ([bb9b9ed](https://github.com/Reaparr/Reaparr/commit/bb9b9edc93a0a1786eb9020a7dbea4134a322a81))
* **Web-UI:** Add Radarr integration setup and connection features ([014ef2d](https://github.com/Reaparr/Reaparr/commit/014ef2d98e752696b24262787b2ef8262afad94d))
* **WebAPI:** Added apiKey authentication to the torznab indexer ([2ee560e](https://github.com/Reaparr/Reaparr/commit/2ee560e7d70b53ae25fcdcf6b403d8a1e7d458aa))
* **WebAPI:** Added changelog discord notification ([#508](https://github.com/Reaparr/Reaparr/issues/508)) ([1e0c69d](https://github.com/Reaparr/Reaparr/commit/1e0c69d61e1d856f2be2d2dfe31b722e91b6c723))
* **WebAPI:** Added changelog discord notification ([a73a0db](https://github.com/Reaparr/Reaparr/commit/a73a0db67db531af16c05f5adb02c4da34035f52))
* **WebAPI:** Added session based authentication to the Downloadclient that mimics QBittorrent ([904dfd1](https://github.com/Reaparr/Reaparr/commit/904dfd1ea92b57401f2f694a15051df1d20a06cc))
* **Web-UI:** Allow markdown to be rendered in the help dialog boxes to improve formatting and adding links ([b98b946](https://github.com/Reaparr/Reaparr/commit/b98b9464f607390e9dbfcad08a710423fe923582))
* **WebAPI:** Implement persistent auth session management for DownloadClient ([fba5e53](https://github.com/Reaparr/Reaparr/commit/fba5e5399637bc04984ddb0db8237bd842f3b5ae))
* **Web-UI:** Links in help text now open a new tab ([7309d2b](https://github.com/Reaparr/Reaparr/commit/7309d2bafff6bae4ac2d918e6f07cc2d7b375ff9))
* **Web-UI:** QOL: When executing Resync Server command, it will no close the dialog and open the correct sync dialog ([abd6703](https://github.com/Reaparr/Reaparr/commit/abd6703e378fb316c619a18e9e82f4f97f41e0dc))
* **Web-UI:** Removed the thick red bar around the media overview bar to a sleek small gray line to be consistent with the rest of the look ([5221d26](https://github.com/Reaparr/Reaparr/commit/5221d26cc028fa225d3974cba577f580ce705e2f))
* **Web-UI:** Sonarr can now be fully automatically configured from the integration page! ([e0da625](https://github.com/Reaparr/Reaparr/commit/e0da6252fcd4f3285ffb83311235210de1d1eb59))


### Performance Improvements

* **Environment:** add IsDevelopmentEnvironment helper and enable sensitive data logging in dev/test ([03afac0](https://github.com/Reaparr/Reaparr/commit/03afac0c201a6276f5b7b0e59eee47589a35a472))
* **Web-UI:** Added an optimization of using the GPU when scrolling fast across media posters ([e62b641](https://github.com/Reaparr/Reaparr/commit/e62b641f0ebc4b91ddfd3b9c8029e917d0ffa0a4))
* **WebAPI:** Hugely improved the performance of loading thumbnail for media posters, this will make navigating much smoother ([3e86fdd](https://github.com/Reaparr/Reaparr/commit/3e86fdd602e03f423ee41073f2b0f7657e38efc4))


### Reverts

* Revert "refactor(WebAPI): Add LibrarySyncJobQueue migration and update model snapshot" ([e4770d6](https://github.com/Reaparr/Reaparr/commit/e4770d6c4dbae582be9fc8ab62ee312fe096055f))

# [0.34.0](https://github.com/Reaparr/Reaparr/compare/v0.33.2...v0.34.0) (2025-10-19)


### Bug Fixes

* **WebAPI:** Added attribute to hide catch all endpoint from swagger document generation ([cea89df](https://github.com/Reaparr/Reaparr/commit/cea89df9ceb0d8049d82be4ebfc4c4ff7e9364c4))
* **WebAPI:** Allow Reaparr to automatically overwrite destination file after downloading and ending up with the same name ([3ea8325](https://github.com/Reaparr/Reaparr/commit/3ea832591bd271fe55f1f84a369447b71019cd94))
* **Web-UI:** Fix an issue where navigating to Plex libraries would duplicate the entry in the side menu ([1a595e0](https://github.com/Reaparr/Reaparr/commit/1a595e046f1a6840e5dda8175dfcae511c0a064c))
* **WebAPI:** Fixed an issue where restarting a download task will throw an error because it could not find the filepath ([8d32e3b](https://github.com/Reaparr/Reaparr/commit/8d32e3bb73e011ee41057378f4d7178ca42b549b))
* **Web-UI:** Fixed the issue with not being able to use username and password ([94c9fe6](https://github.com/Reaparr/Reaparr/commit/94c9fe6e84052a280593302945b3796f54e8b3dd))
* **Web-UI:** Prevent requesting image when needed data is missing ([1e9e2e3](https://github.com/Reaparr/Reaparr/commit/1e9e2e30a9b6bf1b17eae4af8afafb5e1bf37908))


### Features

* **Web-UI:** Add autofill attributes to Plex 2FA verification code to allow autocomplete from password managers ([cccd346](https://github.com/Reaparr/Reaparr/commit/cccd346c41c6c225ef9704eaeb8b2afa1b663f4b))
* **Web-UI:** Added a nice loading fade background to the poster images ([7993472](https://github.com/Reaparr/Reaparr/commit/799347262d6cca0945f56d8c2836540b203ac493))
* **Web-UI:** Added a toggle under Settings => Advanced => Download Manager to disable moving completed downloads out of the Downloads folder ([39e45f3](https://github.com/Reaparr/Reaparr/commit/39e45f3800db5802a2bef41dc41180ff13f2beaf))
* **Web-UI:** Added helpers to the Plex account input fields to allow password managers to fill in the username and password ([f0408d9](https://github.com/Reaparr/Reaparr/commit/f0408d9904cf0083f21c80331f1419503f9ae922))
* **WebAPI:** Reaparr will now download into a single file even though its still multi-threaded downloading. This skips the step of merging seperate parts making downloads faster ([f137f1a](https://github.com/Reaparr/Reaparr/commit/f137f1a449ca4d4bde5900bc8bd1f77f18b1146e))
* **WebAPI:** Support for trusted-proxy header authentication, allowing Reaparr to authenticate users based on a secure header (e.g. X-Auth-User) forwarded by a trusted reverse proxy instead of direct password login. ([36fc086](https://github.com/Reaparr/Reaparr/commit/36fc086bb861cffb002e95292ec7ed245dfb41c1))


### Performance Improvements

* **WebAPI:** Add response cache of an hour to the Plex media thumbnail ([e333f2a](https://github.com/Reaparr/Reaparr/commit/e333f2a7d44fcf81817c71cf8afd483079b9baf8))
* **Web-UI:** Cache Plex media images in the front-end and lower the requested quality ([c3bfe67](https://github.com/Reaparr/Reaparr/commit/c3bfe6791f231d94c6251872500f9b217e54c1bb))
* **WebAPI:** The data send to the front-end to show download progresss is now halved and should make it less likely for out-of-memory issues ([7e78595](https://github.com/Reaparr/Reaparr/commit/7e78595180a450f4158f4a39cd0a0bc06e3de5e6))


### Reverts

* **WebAPI:** Revert adding response caching from FastEndpoints, not needed for 1 endpoint ([8c5c8f2](https://github.com/Reaparr/Reaparr/commit/8c5c8f2feb0ba388c3fd4c8057e18d5b11136020))

## [0.33.2](https://github.com/Reaparr/Reaparr/compare/v0.33.1...v0.33.2) (2025-09-21)


### Bug Fixes

* **WebAPI:** Fixed permission issue on Unraid where it didnt take the PUID and PGID into account ([64332d0](https://github.com/Reaparr/Reaparr/commit/64332d03fd01cfb39edab4dcab18c6c9d81db4f7))
* **WebAPI:** Fixed permission issue on Unraid where it didnt take the… ([#495](https://github.com/Reaparr/Reaparr/issues/495)) ([1d69a47](https://github.com/Reaparr/Reaparr/commit/1d69a47e71ec85df6f28b6ede97d7053ada70573))

## [0.33.1](https://github.com/Reaparr/Reaparr/compare/v0.33.0...v0.33.1) (2025-09-18)


### Bug Fixes

* **WebAPI:** Fixed missing version from the Docker logs ([f8d8d77](https://github.com/Reaparr/Reaparr/commit/f8d8d770d0fc3e41b94c526e9e2288fadf8c9303))

# [0.33.0](https://github.com/Reaparr/Reaparr/compare/v0.32.0...v0.33.0) (2025-09-07)


### Bug Fixes

* **WebAPI:** Added more potential media qualities to parse ([c5888f8](https://github.com/Reaparr/Reaparr/commit/c5888f8deeea0c52346a850ab45876eeced6e747))
* **Web-UI:** Adjust dimensions of media filter menu for improved layout ([1590714](https://github.com/Reaparr/Reaparr/commit/15907146b4dc09e5ccccf0ce9694a407933243e8))
* **Web-UI:** Align media details in the MediaQTable for better readability ([a72aec4](https://github.com/Reaparr/Reaparr/commit/a72aec475fc803460251d4dd0f743ab0c3054ca4))
* **WebAPI:** Fixed a bug where plexLibrary metadata counts were not set correctly ([5c43b9c](https://github.com/Reaparr/Reaparr/commit/5c43b9ccf48738807f2551ce0585537631768919))
* **Web-UI:** Fixed an issue where if the filters were to strict and 0 results were availble, it would say the library would need to be synced ([fdfd5b6](https://github.com/Reaparr/Reaparr/commit/fdfd5b68ff041990bce40b06792f2a422d144bec))
* **Web-UI:** Fixed an issue where Music and Photo libraries were not displayed correctly and warned that they are not yet supported ([a935198](https://github.com/Reaparr/Reaparr/commit/a93519854f4feb065b7daf316f0adbc0220c4005))
* **WebAPI:** fixed missing qualities displaying next to episodes when viewing a TV show in detail ([e0b098e](https://github.com/Reaparr/Reaparr/commit/e0b098ea0fb89f715adf54599a9833cd4e365d77))
* **WebAPI:** Fixed the incorrect version being build into the docker image, leading to 0.0.0 ([336bc5d](https://github.com/Reaparr/Reaparr/commit/336bc5d541fa804329af50574bd9e69011fea28b))
* **WebAPI:** Fixed the issue where AddedAt and UpdatedAt were not parsed correctly, and thus it always displayed and 1970 date in the tv show detail screen ([743a93d](https://github.com/Reaparr/Reaparr/commit/743a93d08d572da44a446756ce7e6b8cb6108934))
* **WebAPI:** Fixed the qualities not being sorted when displayed in the UI ([044039a](https://github.com/Reaparr/Reaparr/commit/044039a93afd077a052b8bb22cc046aaaedd6813))
* **WebAPI:** Fixed the source generated info not being passed down when using LogByType ([a98e553](https://github.com/Reaparr/Reaparr/commit/a98e5537574133d8a3c1c97b8e96e6f72a26cf85))
* **Web-UI:** Fixed warning of missing translation import ([087e47d](https://github.com/Reaparr/Reaparr/commit/087e47d313a1e61589b983cf3863ec285c5bd113))
* **WebAPI:** Possible fix for first time Docker startup where the /Config folder is not owned by Reaparr ([7e13bb6](https://github.com/Reaparr/Reaparr/commit/7e13bb6c2599377c37c74ebc9e98ad0e5e9feda6))
* **WebAPI:** Possible fix for the first time boot of Reaparr crashing due to permission issues ([d8fb422](https://github.com/Reaparr/Reaparr/commit/d8fb422dced9809accb6f6d538a8ffb5354962c5))
* **Web-UI:** Prevent the flash of an warning while a library media overview is still loading ([2706166](https://github.com/Reaparr/Reaparr/commit/2706166fb01d6afaa51292cd94ba744c4f4f4f12))
* **WebAPI:** Retrieve PlexServerId and PlexLibraryId from episode data and add to the preview ([58eab89](https://github.com/Reaparr/Reaparr/commit/58eab8971f12c41137b45c97056627659c697f12))
* **Web-UI:** Selected quality for download is now working ([d192fdd](https://github.com/Reaparr/Reaparr/commit/d192fdddb918925e88d898d309737d3cbbe48e51))
* **WebAPI:** Sometimes Plex does not give any info on the media file, so now we parse the filename to at least determine quality ([175e736](https://github.com/Reaparr/Reaparr/commit/175e736a6d7d875a49e3f94b7af7ea92038ec7a5))
* **Web-UI:** The media filters are now cleared when moving to a different library ([f5863ba](https://github.com/Reaparr/Reaparr/commit/f5863ba4210c66676fb6922ee307f4a5010270af))
* **Web-UI:** Type errors from Vue-i18n upgrade ([27950f7](https://github.com/Reaparr/Reaparr/commit/27950f746d5aa206e7c7b5289b5fc7edc16a7c5d))
* **WebAPI:** Update avatar URL to use higher resolution image when posting a release in Discord ([9eed6ed](https://github.com/Reaparr/Reaparr/commit/9eed6edcfa597f02a9c69517134e9923e0e9ae92))
* **Web-UI:** Update branding and links to reflect Reaparr ([5064c69](https://github.com/Reaparr/Reaparr/commit/5064c69053af4d9d9d34b0aa0e0b85eb42224026))
* **WebAPI:** Update branding to not show links in console ([b089cf0](https://github.com/Reaparr/Reaparr/commit/b089cf0d7c2b3844874eb2cb38a67e1903451e4a))
* **WebAPI:** update logo path in README for correct display ([8a4a8d2](https://github.com/Reaparr/Reaparr/commit/8a4a8d2a9f8aa8dc261a2c8e42b9b2155c1e7dc2))


### Features

* **Web-UI:** Add a background to the glow chips such that they are more readable when hovering over them ([6e8300a](https://github.com/Reaparr/Reaparr/commit/6e8300ae1ee525ba6bb4cc7792e6fa96b5e8a66a))
* **WebAPI:** Added a migration to automatically convert the old named database and settings file to the new Reaparr one ([6c40df2](https://github.com/Reaparr/Reaparr/commit/6c40df2a92f31dca09efc68b6a4b696937c663a1))
* **Web-UI:** Added media quality overview to the Debug buttons page ([d578025](https://github.com/Reaparr/Reaparr/commit/d5780257b31480987f2b1d9405bbbd00cf7b2848))
* **WebAPI:** Added new Reaparr logo ([da89ecd](https://github.com/Reaparr/Reaparr/commit/da89ecdc4bad7cc7e543b511e6a748a43768b29c))
* **WebAPI:** Added svg logo for title ([#483](https://github.com/Reaparr/Reaparr/issues/483)) ([83ea99c](https://github.com/Reaparr/Reaparr/commit/83ea99cbbfe85ee25668dc9571fc6add4246e012))
* **WebAPI:** Added svg logo for title ([940ebd1](https://github.com/Reaparr/Reaparr/commit/940ebd121b31e09e287a76ca4a3c7d54bae0c395))
* **Web-UI:** Changed the navigation drawer icon to more accurately display what it does ([bf9f520](https://github.com/Reaparr/Reaparr/commit/bf9f520ffba479eca84fcb30be5e8a9ac5d56a45))
* **WebAPI:** Compressed ([d6983b2](https://github.com/Reaparr/Reaparr/commit/d6983b2dd9969c8eac4dabe5f3f6dcefcddfb25d))
* **Web-UI:** Enhance download confirmation dialog with media quality display ([49f62d3](https://github.com/Reaparr/Reaparr/commit/49f62d39c5f7611f0ed7fd365f238c2897083d15))
* **Web-UI:** Improved the coloring of media quality chips such that they are more instantly recognizable ([b16b367](https://github.com/Reaparr/Reaparr/commit/b16b367fe9df9f593f0b2ce92b84793a2a96e8e1))
* **Web-UI:** Made the version numbering in the Reaparr logo copy-able from the little V icon ([f295b52](https://github.com/Reaparr/Reaparr/commit/f295b523de1411e39cf79023e7e8a5186c17aa5f))
* **Web-UI:** Media can now be filtered on quality by clicking on the little magnify glass icon in the search bar ([051590a](https://github.com/Reaparr/Reaparr/commit/051590a82b064538f1f6b4088fd5e21055f2e3d0))
* **Web-UI:** TvShows now display all media qualities that are found within the episodes ([a0e72da](https://github.com/Reaparr/Reaparr/commit/a0e72daaa27320ef6737d11bd7a531309d6e8d58))


### Performance Improvements

* **Web-UI:** Moved some rendering logic to display the download preview to the back-end ([a8d71c8](https://github.com/Reaparr/Reaparr/commit/a8d71c8bca5565f0e02e2e00b40c19a19d614270))


### Reverts

* **Web-UI:** Revert Cypress upgrade for now ([d7e0cbe](https://github.com/Reaparr/Reaparr/commit/d7e0cbefc888aebcdad16ed9b190a340a5d9593b))
* **WebAPI:** revert migrations to later combine ([6f34cf2](https://github.com/Reaparr/Reaparr/commit/6f34cf2f3c90c90ee6cfc81ec2da02a9fb43d98e))
* **WebAPI:** revert migration ([ce30c94](https://github.com/Reaparr/Reaparr/commit/ce30c94bbecef163f962786ccfc9712495bc0bdd))
* **WebAPI:** set dotnet install back ([d9d7223](https://github.com/Reaparr/Reaparr/commit/d9d7223a26fa7012ca84cbc443543323f247dcb5))

# [0.32.0](https://github.com/Reaparr/Reaparr/compare/v0.31.1...v0.32.0) (2025-07-20)


### Bug Fixes

* **WebAPI:** fix library sync failing when there is a music library ([ba2def8](https://github.com/Reaparr/Reaparr/commit/ba2def8fc3b99780bbea12365e142c9ede3dee92))
* **WebAPI:** Fixed an issue where duplicate metadata relations could be inserted, throwing exceptions ([840486e](https://github.com/Reaparr/Reaparr/commit/840486e60faa6055eee3cb624cf5e8a7bd80a90a))
* **WebAPI:** Fixed an issue where episodes could not be downloaded ([0939a9f](https://github.com/Reaparr/Reaparr/commit/0939a9f806ba787586d414d2d494456f9f908a83))
* **WebAPI:** Fixed an issue where the database was not reset correctly when an attempted migration failed ([61c58c4](https://github.com/Reaparr/Reaparr/commit/61c58c447c2fe31dc68fce47cea3fec3d8caf7a2))
* **WebAPI:** Fixed an issue where the folder browser would throw exceptions when there were stale file handles ([08ba5f4](https://github.com/Reaparr/Reaparr/commit/08ba5f42e386e9c1f30dd871d5678b3d3a021de8))
* **WebAPI:** Fixed an issue where you could not login with username and password ([0d8f5b0](https://github.com/Reaparr/Reaparr/commit/0d8f5b0436c77d49c4b77f8019bfed2f72951ccb))
* **Web-UI:** Fixed and improved the media filter menu in the searchbar ([67c9713](https://github.com/Reaparr/Reaparr/commit/67c9713aeb03f63ed826936f8ac076c638fd15b4))
* **Web-UI:** Fixed incorrect count of active downloads ([23c2ba0](https://github.com/Reaparr/Reaparr/commit/23c2ba0c2ee31e604f9c8cca567c126063052168))
* **WebAPI:** fixed incorrect genre and country update when syncing a movie library ([5ac503b](https://github.com/Reaparr/Reaparr/commit/5ac503b1b330fb9b74e54e8c918ba333f93e99b7))
* **Web-UI:** Fixed media posters not loading when using firefox with "https-only-mode". Now Reaparr will prioritize https connections and thus prevent this from happening ([7d961bb](https://github.com/Reaparr/Reaparr/commit/7d961bbb7902b6394538141b739dbe159ea9f532))
* **Web-UI:** Fixed missing quality chips from media overview in the front-end ([4eafebb](https://github.com/Reaparr/Reaparr/commit/4eafebb0ca021a0c20b7ebb894f5a635864418de))
* **WebAPI:** Fixed missing quality chips from media overview ([8a81d4c](https://github.com/Reaparr/Reaparr/commit/8a81d4c1e3f7ff386e95d9d2f27a6469ce8a121a))
* **WebAPI:** Fixed the FirstTimeSetup property not reset to true when the database is reset ([1fdd752](https://github.com/Reaparr/Reaparr/commit/1fdd752b3575f8e9e1ff1152c52719d2732fb0fe))
* **WebAPI:** Rename test method to reflect filtering logic for actors with empty keys ([ae0f52b](https://github.com/Reaparr/Reaparr/commit/ae0f52b6fb3226a9db29c60ad2f2fd2c65344432))
* **WebAPI:** Use drive name instead of volume name for file system model when an exception is thrown ([098e84b](https://github.com/Reaparr/Reaparr/commit/098e84b1ac4375f35fc848b19abf11bd8d85dfdf))


### Features

* **Web-UI:** Added a metadata search input field so you can find a specific actor more easily ([5ca067e](https://github.com/Reaparr/Reaparr/commit/5ca067eebe12333dc90b0f2b59eb40fd68cc72e2))
* **Logging:** Added setup for FluentResults integration and result logging configuration ([38d69db](https://github.com/Reaparr/Reaparr/commit/38d69dbfc93f39e9da4e22258d2f5350379d07a9))
* **WebAPI:** allow all media details to be synced into Reaparr, such as subtitles, roles, countries etc ([9793869](https://github.com/Reaparr/Reaparr/commit/9793869d8f2b82b4becf795a0929aeecb95293b7))
* **WebAPI:** enhance media metadata sync with detailed logging and performance tracking ([abd7496](https://github.com/Reaparr/Reaparr/commit/abd749618d8a1d132279ed87f44e1bd29ba7e039))
* **WebAPI:** implement HTTPS prioritization and add ChosenConnection flag when sending all connections ([3cf41cf](https://github.com/Reaparr/Reaparr/commit/3cf41cfc753d77fd3846fe9facbcb337359b4fde))
* **WebAPI:** Make the logging clickable and open the place where something has happened ([a8213ac](https://github.com/Reaparr/Reaparr/commit/a8213ac05af9d42b302d1b445f05b3b5ce4ec7cd))
* **Web-UI:** Make the metadata header in the media overview menu stick to the top to always be visible ([c330bc2](https://github.com/Reaparr/Reaparr/commit/c330bc2b8ba169fd263198edb8393e66c75624c5))
* **Web-UI:** When refreshing a page, instead of displaying 0%, show an indeterminate loading icon ([b6b58a2](https://github.com/Reaparr/Reaparr/commit/b6b58a2c175010b0e7e437863ead4963c0e4ffc5))


### Performance Improvements

* **WebAPI:** greatly improve performance of requesting and querying library metadata such as genre, countries and actors ([f2a1db8](https://github.com/Reaparr/Reaparr/commit/f2a1db80ecce5a00ab8bbf4be04a36b8e1d6b9e0))
* **WebAPI:** greatly improved the performance of loading a media library, this should resolve the 10 min wait with big libraries ([71b1f77](https://github.com/Reaparr/Reaparr/commit/71b1f77883f84dc042f3539a71d43f61e4fc1754))
* **WebAPI:** greatly improved the performance of loading the home page library ([888d3c2](https://github.com/Reaparr/Reaparr/commit/888d3c24c2e4b027bf42595aeea8d95005547c98))
* **Web-UI:** Improve media overview performance by loading the media and metadata at the same time ([ee8a2a3](https://github.com/Reaparr/Reaparr/commit/ee8a2a3a6e132285f7357dffd8e47d5260c8d536))
* **Web-UI:** Made the loading of library metadata not block the media view, just make it load in the background ([319ba83](https://github.com/Reaparr/Reaparr/commit/319ba83443ba889ca6ca6e422e5d7170b171362e))
* **WebAPI:** Minor performance improvement how strings are converted from and to enums ([bae1bf1](https://github.com/Reaparr/Reaparr/commit/bae1bf1e9a32593df19a00e433f3b4dbcbc0bb94))
* **WebAPI:** optimize MD5 hash computation and hex conversion ([d0d5821](https://github.com/Reaparr/Reaparr/commit/d0d58214da5253a9356f57bd0b10d53e60214f29))
* **WebAPI:** optimize media title and genre generation using lazy loading ([336520c](https://github.com/Reaparr/Reaparr/commit/336520cf2789f225d9ad27099c459acdee0413a9))
* **WebAPI:** optimize metadata sync with bulk operations ([ae87a03](https://github.com/Reaparr/Reaparr/commit/ae87a03686025339f94aea169a69500348d524cb))
* **WebAPI:** wrap bulk operations in transactions to ensure consistency ([2739e2e](https://github.com/Reaparr/Reaparr/commit/2739e2e4451913d9c8c57341efbd00813b0ab6b2))


### Reverts

* **WebAPI:** revert snapshot ([4353ecd](https://github.com/Reaparr/Reaparr/commit/4353ecdaea099601b61425c346d13bee9859f9f1))

## [0.31.1](https://github.com/Reaparr/Reaparr/compare/v0.31.0...v0.31.1) (2025-04-27)


### Bug Fixes

* **WebAPI:** Fixed an issue where multiple devices would show up when logging in with Reaparr ([1057d91](https://github.com/Reaparr/Reaparr/commit/1057d91721c8d5b1146d8a3dd05fcbd8c286d6f9))
* **WebAPI:** Fixed an issue where TvShow libraries were not recognized and instead shown as unknown ([06f4d6f](https://github.com/Reaparr/Reaparr/commit/06f4d6f460f5765dd1b3d089cf30d297a7951d64))
* **Web-UI:** Fixed padding around error alert when the library type is unknown ([b9d66e3](https://github.com/Reaparr/Reaparr/commit/b9d66e34932ba20f34ef8d7a180c178c69f22723))

# [0.31.0](https://github.com/Reaparr/Reaparr/compare/v0.30.0...v0.31.0) (2025-04-13)


### Bug Fixes

* **WebAPI:** Fixed an issue where the user could not login with username and password ([f3289c8](https://github.com/Reaparr/Reaparr/commit/f3289c8314144e9e978b907cf15319cb2260a0c5))
* **WebAPI:** Fixed an issue where the user would be logged out of Reaparr when an PlexAccount would have lost access or become unauthorized ([11cb4a5](https://github.com/Reaparr/Reaparr/commit/11cb4a5079a4b6983005618f1cf84c63ba313c8f))
* **WebAPI:** fixed an migration issue due to changing the metadata object change ([cf07a65](https://github.com/Reaparr/Reaparr/commit/cf07a65d4a85ec1283eb9560b993854e51e3ae5e))
* **Web-UI:** fixed Cypress Api port not being set correctly ([35bfc5c](https://github.com/Reaparr/Reaparr/commit/35bfc5c56e805ce3a0e725b3a874da6a03c20c74))
* **Web-UI:** Fixed the Confirm Password for changing the Reaparr credentials to show "Password Required" error after successfully saving ([0b4494d](https://github.com/Reaparr/Reaparr/commit/0b4494dd944fb3fa835b2cfdc33cd8e51434df8b))
* **Web-UI:** Fixed the switching between username/password and token mode. The values were sometimes filled in when validating and not cleared correctly when switching ([17c06ed](https://github.com/Reaparr/Reaparr/commit/17c06ed18d4bc9c5e5eb3c3956c0fd7be7a6cb8a))
* **WebAPI:** Fixed the unmasked env variable not working when running in Docker ([02a8f61](https://github.com/Reaparr/Reaparr/commit/02a8f618503321c1645651760fb92f08fb0460e8))
* **WebAPI:** Separate the custom auth token from the auto filled in from the Plex API ([8bcdc39](https://github.com/Reaparr/Reaparr/commit/8bcdc3994bea8d8c90beb0be84d48aca429075af))


### Features

* **WebAPI:** Added a new env variable LOG_ENV_VARS to dump the env values on Reaparr start-up ([7a1bc26](https://github.com/Reaparr/Reaparr/commit/7a1bc26bd50bf117ea79b7ca2b107dbafe216ec8))
* **WebAPI:** Added endpoints to send Role, Genre and Country library metadata to the front-end ([78610ce](https://github.com/Reaparr/Reaparr/commit/78610ce5b26a762f5b566eedf357a76d5d642d01))
* **Web-UI:** Media can now be filtered by Country, Role and Genre by clicking on the magnify glass icon in the searchbar ([fdb3cfe](https://github.com/Reaparr/Reaparr/commit/fdb3cfe25b119dd9dbb1c596b16ce343af91f597))


### Performance Improvements

* **WebAPI:** Greatly improved performance for generating mock data for the HttpClient handler ([46503ef](https://github.com/Reaparr/Reaparr/commit/46503ef1dcc2e190fec7b6973adf94fe204dabe3))
* **WebAPI:** smaller improved performance for generating mock data for the HttpClient handler ([87c9ec8](https://github.com/Reaparr/Reaparr/commit/87c9ec88d3e63f4cd2fc781b6fe272f8469fad9b))

# [0.30.0](https://github.com/Reaparr/Reaparr/compare/v0.29.1...v0.30.0) (2025-02-01)


### Bug Fixes

* **WebAPI:** Fixed an issue where user data on PlexLibraries was overwritten when refreshing Plex library access ([21c00fc](https://github.com/Reaparr/Reaparr/commit/21c00fc5722ba9b788e0765482e30baa6059e91c))
* **Web-UI:** fixed background jobs active in the front-end not resumed when refreshing the page ([3b8a113](https://github.com/Reaparr/Reaparr/commit/3b8a113afd4307a6bab712aab09cdfbccbf2781c))
* **Web-UI:** fixed cypress boot process by using es-module import ([4bf512e](https://github.com/Reaparr/Reaparr/commit/4bf512e34257bcef8508a532ad6aafc965f0c65c))
* **WebAPI:** Fixed incorrect available space calculation when using a root path "/" ([5ffe479](https://github.com/Reaparr/Reaparr/commit/5ffe47945c02222b7c463d75e0a83e7b6209eff7))
* **WebAPI:** Fixed missing restart button on downloadtasks that are in an move or merge error state ([4b40878](https://github.com/Reaparr/Reaparr/commit/4b408781774faedcaf07dec9b059146152d82b01))
* **WebAPI:** Fixed multiple download tasks merging/moving files, in most cases this will just make it slower for all so now this is limited to 1 ([6ba3cfb](https://github.com/Reaparr/Reaparr/commit/6ba3cfbb7d7641c790cd970ad8db401f2c897a80))
* **WebAPI:** fixed percentage miscalculation when Reaparr is syncing the media ([af5da57](https://github.com/Reaparr/Reaparr/commit/af5da5713726985bfa0e0035b63bf240bcefa373))
* **WebAPI:** Fixed the default destinations not being shown in the PlexServer settings dialog ([cb55c0b](https://github.com/Reaparr/Reaparr/commit/cb55c0b6fd8f29285ea4da309b14662da410ebc4))
* **Web-UI:** Fixed the sync media server background job not updating correctly in the front-end ([37f22f1](https://github.com/Reaparr/Reaparr/commit/37f22f1241241c4bda043c55b5cb8f67bf154af8))


### Features

* **Web-UI:** A plex access report is now shown when refreshing a Plex account access in the account menu ([dbf9d80](https://github.com/Reaparr/Reaparr/commit/dbf9d80712568b075683b21ae8600d7a0d67907f))
* **WebAPI:** Add property whether a server is offline and therefore could not determine the plex libraries ([e92fb3a](https://github.com/Reaparr/Reaparr/commit/e92fb3a62ef19da77cf48dd11430eadb676b784e))
* **Web-UI:** Added a click option under server when there are no libraries to refresh access more easiliy for new users ([8734864](https://github.com/Reaparr/Reaparr/commit/873486460e247447aaf4e520f050eb61916f6ed1))
* **Web-UI:** Added a Plex Account Access Report which will show when refreshing the PlexAccount access: Account menu in top bar => refresh account ([2d76444](https://github.com/Reaparr/Reaparr/commit/2d7644485f0a29545c86d98e1a35e941b52c87d5))
* **WebAPI:** Added endpoint for server and library access refresh ([e176bf1](https://github.com/Reaparr/Reaparr/commit/e176bf1a35e60d7fa0598066d393f7f0fffa3adf))
* **Web-UI:** Display when a server connection is through Plex as a relay in the server settings ([6293e8e](https://github.com/Reaparr/Reaparr/commit/6293e8e5fb5d1fa9f0c9dc01fde5e3bd4d357ab0))
* **Web-UI:** Hovering over a tv show poster will show how many seasons and episodes there are ([3c6c5e1](https://github.com/Reaparr/Reaparr/commit/3c6c5e1fe43a86f588673a88671deec7a85c4b5f))
* **Web-UI:** Improved the look of all badges, such as the little number on top of the notification button and background activity toggle ([fe3454a](https://github.com/Reaparr/Reaparr/commit/fe3454a664b5bd5cab1eb444e494563e6e927f30))
* **Web-UI:** Improved the look of all chips, such as the quality circles on movie posters by making them glow ([6e63aeb](https://github.com/Reaparr/Reaparr/commit/6e63aebf6a88ae62683343deb9b1eabbf34915fa))
* **WebAPI:** Reaparr Docker images will now contain meta information based on the Opencontainers.image-spec ([b5ac1aa](https://github.com/Reaparr/Reaparr/commit/b5ac1aaaa5b8c2a1bd8fdb861b68f5daffcde0f7))
* **Web-UI:** Pressing the Download action will now show a loading icon and disable other actions to make it dummy proof and prevent multiple commands ([9f2323e](https://github.com/Reaparr/Reaparr/commit/9f2323eb5657fec74b34afdae9af2f30638e94ba))


### Performance Improvements

* **WebAPI:** Do not send the download actions with every download update, this will be determined by the front-end ([35c70c4](https://github.com/Reaparr/Reaparr/commit/35c70c4f9fceacb4959356c0709c0a0652f18acc))
* **WebAPI:** Removed unused properties from the ResultDTO response class ([a3df362](https://github.com/Reaparr/Reaparr/commit/a3df36247e1131267c72f1e96831d9d3bea0a40d))

## [0.29.1](https://github.com/Reaparr/Reaparr/compare/v0.29.0...v0.29.1) (2025-01-19)


### Bug Fixes

* **WebAPI:** Fixed an issue where two downloads on the same server could happen, now an extra check is added to prevent this ([1b33455](https://github.com/Reaparr/Reaparr/commit/1b33455d634ca98d156d454d95fe3e83e93ce81b))
* **Web-UI:** Fixed the duration display with the correct zero padding ([5d7b258](https://github.com/Reaparr/Reaparr/commit/5d7b25891c2dd6f3011cc7b1b186421fa48c7e39))
* **WebAPI:** Fixed the issue again where download task selection would stall due to incorrect status determination ([f300a0f](https://github.com/Reaparr/Reaparr/commit/f300a0f4fded8c7b5e56db4a13a4016a729be7c2))
* **WebAPI:** possible fixed the download exceptions that can happen due to bad connections and now Reaparr retrying that ([961b65e](https://github.com/Reaparr/Reaparr/commit/961b65e50ecf8a741a1e1aa53770f0899e528380))


### Performance Improvements

* **WebAPI:** micro improvement by removing autofac dependency assembly scanning in Application project ([0e708a6](https://github.com/Reaparr/Reaparr/commit/0e708a68e4c27c928a58c7a114181cee26078242))

# [0.29.0](https://github.com/Reaparr/Reaparr/compare/v0.28.0...v0.29.0) (2025-01-18)


### Bug Fixes

* **WebAPI:** abort boot sequence when config or database cannot be set ([adc7337](https://github.com/Reaparr/Reaparr/commit/adc73371d9fc388a4b3e423fd9955cc6cbefe2ac))
* **Web-UI:** added a page load overlay when logging in ([37ac772](https://github.com/Reaparr/Reaparr/commit/37ac772af6cab5bbb3d58b6d3e6fd9cce32f8c2f))
* **Web-UI:** agreeing to the disclaimer is now stored in the settings file ([99e8a43](https://github.com/Reaparr/Reaparr/commit/99e8a43588acafd849af6ebe76afa33b32438373))
* **Web-UI:** allow authentication status endpoint to be viewed anon ([6509b9c](https://github.com/Reaparr/Reaparr/commit/6509b9ca99b30cbd0aad9ec6036460ebc5d845dc))
* **Web-UI:** always hide horizontal scroll bar, 99% is always a few pixels ([355b681](https://github.com/Reaparr/Reaparr/commit/355b68199853fa3bf41430edb40a1b6cda3f03a3))
* **WebAPI:** authentication now is valid for 6 hours ([c593e11](https://github.com/Reaparr/Reaparr/commit/c593e1197134253df61408087cffb58d33dd6756))
* **Web-UI:** convert API exceptions due to error codes to ResultDTO ([59d90f7](https://github.com/Reaparr/Reaparr/commit/59d90f76fbc5660f45e37699749b336a5292f2e0))
* **Web-UI:** Finishing the setup process will not require a full page reload anymore, making the transition much smoother ([ae6874b](https://github.com/Reaparr/Reaparr/commit/ae6874b34814848031bd97bfae67b209c4a1c483))
* **WebAPI:** fix a dev release being made when only the readme has changed ([ac14418](https://github.com/Reaparr/Reaparr/commit/ac14418ef3bd8fe91e6d67d5210352fa9a1a7322))
* **Web-UI:** fix blank screen when setting up a new database ([3f53c43](https://github.com/Reaparr/Reaparr/commit/3f53c43e0b9c25d102efd11ae67262d3ce2e08cf))
* **WebAPI:** fix misconfigured authentication, everything working perfect now ([e993733](https://github.com/Reaparr/Reaparr/commit/e9937332d763a88bc1c36c5f6bea61637ac61a9e))
* **Web-UI:** fix the alphabet letters not working and displaying when scrolling through the media ([c27f111](https://github.com/Reaparr/Reaparr/commit/c27f11131ed2b67703a8620a757e6621825b8ace))
* **Web-UI:** fix the cypress configuration to run in CI/CD ([9aa4283](https://github.com/Reaparr/Reaparr/commit/9aa428325e032f0275188de8c9af7e19bcce34b2))
* **Web-UI:** fix the extra scrollbar that appears on the media page ([b92f06b](https://github.com/Reaparr/Reaparr/commit/b92f06b1153f843b2bb8e090bed804e59d90d4b0))
* **Web-UI:** Fixed a bug where a PlexToken needed a special character to register ([51ea3ef](https://github.com/Reaparr/Reaparr/commit/51ea3ef1a4ab6d2cca6c8fc5d52d090bdf9efc7a))
* **WebAPI:** Fixed a download status to download task phase conversion issue that could cause errors when picking the next download ([acb5b88](https://github.com/Reaparr/Reaparr/commit/acb5b885ba218bca1580993e4a5b252572ccaab8))
* **WebAPI:** Fixed an aggregate download status conversion issue that could cause errors when picking the next download and stalling ([2510fb5](https://github.com/Reaparr/Reaparr/commit/2510fb57728a6fef0468658cf4127b8e4ded293e))
* **Web-UI:** fixed an issue were some stores were not reset when logging out ([916dbad](https://github.com/Reaparr/Reaparr/commit/916dbadcb1190b10c813adca01acf07acd5f617c))
* **WebAPI:** Fixed an issue where not all episodes were linked to a season due to missing data, this is now resolved by using a different parameter to match ([38148ff](https://github.com/Reaparr/Reaparr/commit/38148ff2ff0a2e624408539d7c0e3846e6b38a2d))
* **WebAPI:** fixed an issue where the PlexAPI returning and 401 will log the user out of Reaparr ([ae6befc](https://github.com/Reaparr/Reaparr/commit/ae6befc7209d51800314dae1d65bfc1a91371ba4))
* **Web-UI:** fixed javascript exception when there is no media available in the media overview ([ad6c7ad](https://github.com/Reaparr/Reaparr/commit/ad6c7ad0bfdbd7504e27e22c9bd7a9560bd03768))
* **Web-UI:** fixed missing translations for the account input fields validation errors ([ddac5cb](https://github.com/Reaparr/Reaparr/commit/ddac5cbf08e97a02b3214658ad2348b49c669111))
* **Web-UI:** Fixed missing translations for the download-confirmation destination options ([b9ff5c2](https://github.com/Reaparr/Reaparr/commit/b9ff5c2b6a5e374c718deb9ebcefb9d013ee014b))
* **Web-UI:** fixed missing translations for the password input field validation errors ([b1178be](https://github.com/Reaparr/Reaparr/commit/b1178bebe1d4714fa406bd46864fa69c61725075))
* **Web-UI:** fixed missing translations from the background activity toggle ([a2d914d](https://github.com/Reaparr/Reaparr/commit/a2d914d7163440d1ea53ad3c83cffd4570f32a61))
* **Web-UI:** fixed the download confirmation destination path not triggering the download when selecting an episode ([9a0d5fb](https://github.com/Reaparr/Reaparr/commit/9a0d5fb30163c203070c4a074ea3ccfa2b3582a2))
* **Web-UI:** fixed the layout of the custom download destinations in the download confirmation window ([20f4dba](https://github.com/Reaparr/Reaparr/commit/20f4dba8ff0285da5fe8a8af52ee948ffb57afe7))
* **Web-UI:** fixed the missing title and ico ([006d10b](https://github.com/Reaparr/Reaparr/commit/006d10bf38077ed2d94a056f0e916794341845fa))
* **Web-UI:** fixed the outlining of the media table when viewing a media library ([ed11014](https://github.com/Reaparr/Reaparr/commit/ed110142e047bbb76acc18a937a3d390820ef6d8))
* **Web-UI:** fixed the setup and discord popups not appearing again when already on the setup page ([a0f8d37](https://github.com/Reaparr/Reaparr/commit/a0f8d37fbfb897cec3d7b70193605adef097060c))
* **Web-UI:** fixed the static background not stretching when viewing on 4k size ([9bd68d7](https://github.com/Reaparr/Reaparr/commit/9bd68d701d16f4ba4efab90b0c7be3aebf6c2e2c))
* **WebAPI:** Fixed the verbose log strings in the Download task logging, now its more clear ([67eb960](https://github.com/Reaparr/Reaparr/commit/67eb9607fe17c51cdc7a204c54f449c2c5402221))
* **WebAPI:** fixed the web ui not being visible when not logged in ([ca451e3](https://github.com/Reaparr/Reaparr/commit/ca451e3a9a56fd334332dc9d095f81e55b5fa36c))
* **Web-UI:** further cleanup of layout ([a376117](https://github.com/Reaparr/Reaparr/commit/a376117fa491d378073b4d587a1650daf6a50691))
* **Web-UI:** ignore .idea folder with eslint ([b538bac](https://github.com/Reaparr/Reaparr/commit/b538baca91a3fd60874c1287f32e714bd877d58d))
* **Web-UI:** prevent the settings store from failing when resetting and then using it ([612df2a](https://github.com/Reaparr/Reaparr/commit/612df2aef03ead5463e39feaf7ca441316ef60f1))
* **WebAPI:** removed duplicate call ConfigureApplicationCookie ([8ac26cf](https://github.com/Reaparr/Reaparr/commit/8ac26cf936095923cf597d87cdbaeaf640123aa4))
* **WebAPI:** stop container when failing to create config file ([451d94c](https://github.com/Reaparr/Reaparr/commit/451d94c5a0325fe69043577b26fb0eba4c58bec2))


### Features

* **Web-UI:** Add rememberMe option to the login screen and show when the user is timed-out due to failed attempts ([de979ae](https://github.com/Reaparr/Reaparr/commit/de979aeb3def9e6f7d4a2fc5d352d068faf8c537))
* **Web-UI:** Added a login page to finally secure Reaparr ([7ea5804](https://github.com/Reaparr/Reaparr/commit/7ea58048fcf5c7cc701ef67ad8cb196830457c84))
* **WebAPI:** added endpoints to update and get the Reaparr app credentials ([064557a](https://github.com/Reaparr/Reaparr/commit/064557aa521ba031c51d0cd8b5e9694f262f0120))
* **Web-UI:** added forgot password link to the login window ([9365296](https://github.com/Reaparr/Reaparr/commit/9365296179183477d12d692adeb622b71e983ded))
* **Web-UI:** added password strength to the Authentication section ([b70885b](https://github.com/Reaparr/Reaparr/commit/b70885b1e91ee70191a5b49e31b66baea8e8fe07))
* **WebAPI:** Added remember me to keep the being logged in when the browser is restarted ([12009aa](https://github.com/Reaparr/Reaparr/commit/12009aa1ce71f487ce07c7755828058999225894))
* **WebAPI:** dev releases not have their release notes generated, making it easier to see what is fixed  a31c5e ([6e639ff](https://github.com/Reaparr/Reaparr/commit/6e639ff1166cf00832711c17851fd550ad0b4b06))
* **WebAPI:** dev releases not have their release notes generated, making it easier to see what is fixed ([8199e4d](https://github.com/Reaparr/Reaparr/commit/8199e4de9b9c6ef442261be2f0bf4381f6c54f02))
* **Web-UI:** Greatly improved the layout of the settings and made it more screen size responsive, it's almost the same as to how Sonarr/Radarr does it, and it looks much better now ([8c7d03f](https://github.com/Reaparr/Reaparr/commit/8c7d03f3160c18f6e2ea7f01fed1a111efffd290))
* **Web-UI:** Removed the option to skip the setup process, now Reaparr will automatically redirect to the setup page ([132ab0a](https://github.com/Reaparr/Reaparr/commit/132ab0a5a4b040e895cfe500bc9ecd2afe83ed38))
* **Web-UI:** removed the slider from the download speed limit as it was just annoying to use ([48a91e8](https://github.com/Reaparr/Reaparr/commit/48a91e8a3cf696d93cb57444555501cf5da38b76))
* **Web-UI:** revamped the setup process by adding a disclaimer and a way to change the default login credentials ([54eb361](https://github.com/Reaparr/Reaparr/commit/54eb361b962c781dcbc065ca9d6da8b4b8411114))
* **WebAPI:** The Reaparr app user credentials can now be reset by setting the ResetCredentials to true in the settings file ([c4a2d6c](https://github.com/Reaparr/Reaparr/commit/c4a2d6c9fd96774568b0b1f9ab779651c1390a79))
* **Web-UI:** The Reaparr login username and password can now be changed ([9d47d45](https://github.com/Reaparr/Reaparr/commit/9d47d4594b4a2e485a0bddda515b27c4c7b0c79b))
* **Web-UI:** turned the account selector button in the appbar to the same style as the other buttons ([328156f](https://github.com/Reaparr/Reaparr/commit/328156fbfa9511a414bddccfe490313418ba33b8))


### Reverts

* **Web-UI:** Revert upgrading swagger-typescript-api and Typescript ([eef29de](https://github.com/Reaparr/Reaparr/commit/eef29de2b4edcfe28f5abf8830854430b0afe853))

# [0.28.0](https://github.com/Reaparr/Reaparr/compare/v0.27.0...v0.28.0) (2024-12-22)


### Features

* **Web-UI:** In the DownloadConfirmation window, you can now select the destination for the media you're about to download ([35d3411](https://github.com/Reaparr/Reaparr/commit/35d3411915433ea89aabbf6fd23186695393288e))

# [0.27.0](https://github.com/Reaparr/Reaparr/compare/v0.26.0...v0.27.0) (2024-12-19)


### Bug Fixes

* **Web-UI:** Added a bit of padding around elements in the HelpRows ([22f7977](https://github.com/Reaparr/Reaparr/commit/22f7977e64b24a11d6acdc817e1db26024fee5e3))
* **Web-UI:** Added a more reliable way of displaying the library metadata by going of the media api call instead of the library call ([76a4194](https://github.com/Reaparr/Reaparr/commit/76a41946771f46406fdda294e81b9f59224f4dee))
* **WebAPI:** Added missing new download status to the aggregation method ([4d5cccf](https://github.com/Reaparr/Reaparr/commit/4d5cccf06b3aa38b372f81eb30676c746da000d0))
* **WebAPI:** Allow more retries when downloading a file before erroring out ([3e67bc4](https://github.com/Reaparr/Reaparr/commit/3e67bc4ce0dd15259fbcdb33d755177cb8fe719b))
* **WebAPI:** Allow TaskCanceledException for FileMergeJob when pausing the job ([b5ac742](https://github.com/Reaparr/Reaparr/commit/b5ac742265dc4bb6ab511ed73b5e4106450f5831))
* **WebAPI:** Allow X-Reaparr-Version header in the CORS ([b69fc95](https://github.com/Reaparr/Reaparr/commit/b69fc95485c2e25d58dc1d350727914c3e2f2140))
* **WebAPI:** Calculate progress when manually updating the download task status during testing ([0cc8fca](https://github.com/Reaparr/Reaparr/commit/0cc8fcac825bd12d6278cfff303e1275c8d9284d))
* **Web-UI:** Clicking the discord button will now open the discord invite dialog and not the invite link directly ([56ae561](https://github.com/Reaparr/Reaparr/commit/56ae561a224dce2231a83ea9e538c5ab1d7a2d52))
* **WebAPI:** Display the dev version in the boot log correctly ([f275e1d](https://github.com/Reaparr/Reaparr/commit/f275e1dd7c209981863a30f3c927136a4e49706c))
* **WebAPI:** Fixed 0% percentage when downloadtask is completed ([9ba99de](https://github.com/Reaparr/Reaparr/commit/9ba99de686d576203401279fec38afa7979262e5))
* **WebAPI:** Fixed incorrect error message hiding the exception when a download is being retried ([c6d9840](https://github.com/Reaparr/Reaparr/commit/c6d9840aed87c931a78e50d495a695908e013ed9))
* **Web-UI:** Fixed incorrect server sorting in the server drawer, it's now all owned servers and then alphabetically ([ebbbbe2](https://github.com/Reaparr/Reaparr/commit/ebbbbe2a944fa0f990ed51630020e4e884f2f07c))
* **WebAPI:** Fixed merge/move progress miscalculating the transfer speed  and therefore the time remaining ([ade2109](https://github.com/Reaparr/Reaparr/commit/ade210969fe17d776c923492984516aa9841e967))
* **WebAPI:** Fixed missing mergePaused and movePaused status from DownloadTask parent tree status calculation ([41325e8](https://github.com/Reaparr/Reaparr/commit/41325e8d08d661b72474ba82275b555921ac7d79))
* **Web-UI:** Fixed Plex Accounts not refreshing when 1 is deleted ([f76b1c5](https://github.com/Reaparr/Reaparr/commit/f76b1c5184f17d8f747cda30919c1274e2ac46bb))
* **Web-UI:** Fixed the download button appearing without anything selected to download ([5e5dca1](https://github.com/Reaparr/Reaparr/commit/5e5dca1315b1999378f558966b400b57c48d4667))
* **WebAPI:** Fixed the DownloadWorkerTasks not being cleaned up after the download task is done ([c7c4044](https://github.com/Reaparr/Reaparr/commit/c7c4044ff06d1c7b583e10f142ed236a2e0230f5))
* **WebAPI:** Fixed the incorrect time remaining on the TvShow level, now it displays it based on the speed of the download and the remaining total data to be downloaded ([f1758f4](https://github.com/Reaparr/Reaparr/commit/f1758f485c9a4e917f29f60831a131f3d809ed07))
* **WebAPI:** Fixed tvshow folder being left behind after it has been moved/merged from the download folder ([21a9d32](https://github.com/Reaparr/Reaparr/commit/21a9d32a2acbdd03796b7eb3a9dac2482b759d6f))
* **Web-UI:** fixed typecheck and eslint errors ([5397b0d](https://github.com/Reaparr/Reaparr/commit/5397b0d91019c0011342ebaf8287a28895d35b09))
* **WebAPI:** Generate Test Database first before setting up Autofac container ([243dd0b](https://github.com/Reaparr/Reaparr/commit/243dd0b18a587fbf1e8cd6a5450b59bd2688c691))
* **WebAPI:** possible fix for inaccurate download speed calculation ([42ef74a](https://github.com/Reaparr/Reaparr/commit/42ef74ab0466e8d79663975fa46d603377fd02d2))
* **WebAPI:** Remove unneeded update of updating the DownloadWorkerTasks when merging files ([c9246a2](https://github.com/Reaparr/Reaparr/commit/c9246a29bb1e7cdb708561fe432a357931d2afb5))


### Features

* **Web-UI:** Added a new background activity dialog when the Plex library media is syncing ([c5269bd](https://github.com/Reaparr/Reaparr/commit/c5269bda84b38630759c7f99a2acbc83d4977e2b))
* **Web-UI:** Display a different version in the WebUI when using the development build ([9d50ab2](https://github.com/Reaparr/Reaparr/commit/9d50ab214afb5ae6f11e739b9684e3774ec4976d))
* **WebAPI:** Shutting down the docker container will pause the active downloads ([2e8a788](https://github.com/Reaparr/Reaparr/commit/2e8a78813924fadee8bea025e62778b32a136c4b))


### Performance Improvements

* **Web-UI:** fixed a memory leak that was creating way to many routes for Cypress to work ([3c725c8](https://github.com/Reaparr/Reaparr/commit/3c725c85671b2915ed6bc41b3db667ed69e8a3de))


### Reverts

* **Web-UI:** revert setting transparent background to !important as it messes up other coloring ([8c8c599](https://github.com/Reaparr/Reaparr/commit/8c8c5997069e9fae437b88f2be6dbd7afe9261f5))

# [0.26.0](https://github.com/Reaparr/Reaparr/compare/v0.25.0...v0.26.0) (2024-11-26)


### Bug Fixes

* **Web-UI:** Fixed download selection not triggering when selecting a tv show episode ([d726e50](https://github.com/Reaparr/Reaparr/commit/d726e5035457a0d123c442e238f8b61966056553))
* **Web-UI:** Fixed missing scrollbar when viewing many download tasks on the download page ([7afecc4](https://github.com/Reaparr/Reaparr/commit/7afecc41affbf5cbccfe78cbe2c5a814c2b97334))
* **Web-UI:** Fixed the media selection dialog not closing after setting the selection ([746d700](https://github.com/Reaparr/Reaparr/commit/746d700f00984b844de3aa6b7c11a9c007c4177d))


### Features

* **Web-UI:** Added discord invite dialog which is shown once ([73a9ab1](https://github.com/Reaparr/Reaparr/commit/73a9ab1f04cfa8fbf1cce6687a6bd141293585ee))

# [0.25.0](https://github.com/Reaparr/Reaparr/compare/v0.24.0...v0.25.0) (2024-11-21)


### Bug Fixes

* **Web-UI:** Added missing text when there is no background activity ([b9ec0e6](https://github.com/Reaparr/Reaparr/commit/b9ec0e678e059d88f1113174ff227932099338ac))
* **Web-UI:** cleaned up the styling of the download speed limit slider and input ([4e2da9e](https://github.com/Reaparr/Reaparr/commit/4e2da9e08b23467620f90854bd3f19045fd6a907))
* **WebAPI:** Custom connection that are added will not be deleted when the server is retrieving connections from the PlexAPI ([785d6c6](https://github.com/Reaparr/Reaparr/commit/785d6c66d4ec39bd7bf56807c662c05cc13d4b94))
* **WebAPI:** Don't refresh and sync library media when no connection can be established ([51508a9](https://github.com/Reaparr/Reaparr/commit/51508a96f3d0fc67d90ca024b4b7fc901e2204ec))
* **WebAPI:** Fixed an issue where dupplicate connections for PlexServers would all be discarded instead of at least one server being that connection assigned ([5221d5b](https://github.com/Reaparr/Reaparr/commit/5221d5bf5b8a4b78cac2cb0726cfdec23da5f148))
* **WebAPI:** Fixed an issue where missing properties that were marked required when deserializing JSON would throw exceptions, now it will use the default value set without exceptions ([97c450e](https://github.com/Reaparr/Reaparr/commit/97c450eb474bc8304744fc6ddd05578e19161c1e))
* **Web-UI:** Fixed an issue where the root selection box would not work on the tv show detail page until a child selection had been made ([3cf237a](https://github.com/Reaparr/Reaparr/commit/3cf237a963cb2336afb1273c560c8886f305eb16))
* **Web-UI:** Fixed auto scroll to last item viewed not working when viewing all TvShows ([9e91b22](https://github.com/Reaparr/Reaparr/commit/9e91b22539141182a62f2d988421810fb3843f38))
* **Web-UI:** Fixed bug where when a server has no-connections that it would be displayed as if it did have in the checkServerConnectionsDialog ([2dc7e01](https://github.com/Reaparr/Reaparr/commit/2dc7e010e4f531483a82a7e0097654fff7741433))
* **Web-UI:** Fixed changed job name causing the connections progress dialog to not show ([016fac2](https://github.com/Reaparr/Reaparr/commit/016fac27784e45b2ec6699a1eb5a71b6ebbe286b))
* **WebAPI:** Fixed inaccurate downloadspeed, it now uses the last few seconds as a metric instead of the entire download duration ([b634756](https://github.com/Reaparr/Reaparr/commit/b6347569a502317aea90ebdc162238bf9f425713))
* **WebAPI:** Fixed missing plex token to retrieve media poster when viewing tv show detail ([479924e](https://github.com/Reaparr/Reaparr/commit/479924ecbdaa4bda9931eb97f934554c82dcace7))
* **Web-UI:** Fixed missing scrolling bars when opening a tv show detail page and opening the season overview ([6d1fc03](https://github.com/Reaparr/Reaparr/commit/6d1fc038c1f43a99a19f109fb50f6a7c6f9a3d53))
* **WebAPI:** Fixed not retuning the next download task when it is downloading ([cd9861a](https://github.com/Reaparr/Reaparr/commit/cd9861a30ba2dd6f52c706c3ab0d89a14f8c51f9))
* **WebAPI:** Fixed the DownloadQueue not correctly determining if a server is online ([7794792](https://github.com/Reaparr/Reaparr/commit/7794792d579617d16ba5ad4835becc323dec57f3))
* **WebAPI:** Fixed the endpoint for hiding notifications ([726e54c](https://github.com/Reaparr/Reaparr/commit/726e54c8c1add58236cd14f749edb7f59bb53177))
* **Web-UI:** Fixed the incorrect help text for the Re-sync media command in the server settings ([1ee526c](https://github.com/Reaparr/Reaparr/commit/1ee526c463676233527399c8edbb85a694506a05))
* **WebAPI:** Fixed the incorrect sortIndex when requesting all media ([58a82cb](https://github.com/Reaparr/Reaparr/commit/58a82cbffe74ee0af43d1139a95b6f941b43b19f))
* **Web-UI:** Fixed the jumpy effect when loading the page with all the media posters which goes from 1 column to the correct width ([ee4ed8f](https://github.com/Reaparr/Reaparr/commit/ee4ed8f298aa31bfd4f5b7239e433e21b1edb7b1))
* **Web-UI:** Fixed the LanguageSelect size ([444a680](https://github.com/Reaparr/Reaparr/commit/444a6802fe20b72808ea30282ce3fa756cb33876))
* **Web-UI:** Fixed the low resolution of media images in the posters ([ad498b5](https://github.com/Reaparr/Reaparr/commit/ad498b5dc19a06b26d9acdf8f23a564531747983))
* **Web-UI:** Fixed the missing background when viewing a tv-show detail ([a28951d](https://github.com/Reaparr/Reaparr/commit/a28951d98c30ce981512585d4078eddd97833d0e))
* **Web-UI:** Fixed the notification drawer visibility and displaying notifications ([417b5b7](https://github.com/Reaparr/Reaparr/commit/417b5b79fae5b3b9560b0199b5c8bad5f50e56c3))
* **WebAPI:** Fixed the Plex account setup process failing when there is a server with no connections ([88504cf](https://github.com/Reaparr/Reaparr/commit/88504cfc3a5ba48053e55d61d87d98702cc269d2))
* **WebAPI:** Fixed the stopped status for a DownloadWorker not propagated properly due to premature termination and disposal ([fdce761](https://github.com/Reaparr/Reaparr/commit/fdce7611c989897a0b7f6c8f6cf08aaa00af7190))
* **Web-UI:** Fixed the ugly check background when clicking the view button in the media overview ([4462274](https://github.com/Reaparr/Reaparr/commit/446227487c561c796348e38e5b7ba88a59880423))
* **WebAPI:** Fixed the verificationCode initialized to null when returning PlexAccounts from the API ([3bc1a04](https://github.com/Reaparr/Reaparr/commit/3bc1a0435e93e62c5432c29d6dcddaf2cda87542))
* **Web-UI:** Fixed typescript errors ([0f8c8cb](https://github.com/Reaparr/Reaparr/commit/0f8c8cbcf002e9908f63693ba08ddc3a9c652026))
* **Web-UI:** Lot of polish fixes to the detail page for tv show media ([2e4c336](https://github.com/Reaparr/Reaparr/commit/2e4c336d084ab6358f02c4faf50c1376061a7b86))
* **Web-UI:** Prevent unneeded all media overview refresh when no media options have changed in the dialog on close ([ec1a613](https://github.com/Reaparr/Reaparr/commit/ec1a6134d5838ffd110679f913deb1480734f6af))
* **WebAPI:** The IsOwned on a server is now determined if there is an PlexAccount setup that is the owner ([f04f9bc](https://github.com/Reaparr/Reaparr/commit/f04f9bc6890fa242186c5bb85f1a8b894ff956ed))


### Features

* **Web-UI:** Add media switch for the overview page by clicking on the header title ([305a96e](https://github.com/Reaparr/Reaparr/commit/305a96e30c9704c32cfdd0916942675262af8e9e))
* **Web-UI:** Added background activity button to the appbar and removed the background animation toggle button ([c3adaf3](https://github.com/Reaparr/Reaparr/commit/c3adaf30efc0dd39b133811f4111a02d12921e3a))
* **Web-UI:** Added button in the Plex server settings to create custom connections to connect to a Plex server ([65c792e](https://github.com/Reaparr/Reaparr/commit/65c792ee82381b20ea073c36e7b17ed430c3d5db))
* **Web-UI:** Added button to freely generate tokens in the Account dialog when an account has a username and password authentication ([87a822e](https://github.com/Reaparr/Reaparr/commit/87a822e50deb3b2181db2ef9d49fc39f3c39ab2a))
* **WebAPI:** Added CreateConnectionEndpoint ([64a07eb](https://github.com/Reaparr/Reaparr/commit/64a07eb8bcad0cfd57b0765491303604cae70ada))
* **WebAPI:** Added endpoint for generating tokens for Plex accounts ([a67da40](https://github.com/Reaparr/Reaparr/commit/a67da40a16b894c9aac582cfb01558fb75f5f575))
* **WebAPI:** Added endpoints for updating and deleting Plex connections ([4d9a8ed](https://github.com/Reaparr/Reaparr/commit/4d9a8ed6779f0669713917b0320e376c89aa2d96))
* **Web-UI:** Added media options button to the media overview ([faf9e55](https://github.com/Reaparr/Reaparr/commit/faf9e5575e33eb6fb73829c6e5214efd34d77b35))
* **Web-UI:** Added media overview filter options to hide media from owned servers and from offline libraries ([fd49fd4](https://github.com/Reaparr/Reaparr/commit/fd49fd4d43b0df3f130441745a15c498dd05772c))
* **Web-UI:** Added menu to the activity button of running jobs ([b4ec627](https://github.com/Reaparr/Reaparr/commit/b4ec6277b118efad0717c7299685727c77ad54fd))
* **WebAPI:** Added new endpoint for retrieving all media of all servers to have 1 big overview ([b3f5f7d](https://github.com/Reaparr/Reaparr/commit/b3f5f7d6b1e4db9795d9901ce5f2f938cee8279b))
* **Web-UI:** Added override for data types in Cypress tests ([3a53c0e](https://github.com/Reaparr/Reaparr/commit/3a53c0e8f073857d7767d3919a5e9324be2eea03))
* **Web-UI:** Added Server Unreachable status to a download when the server goes down while downloading ([1f8bd86](https://github.com/Reaparr/Reaparr/commit/1f8bd86c92351cde3968de9dd559379610d37ab4))
* **Web-UI:** Added the quality of the episode in the tv show detail overview ([33c1080](https://github.com/Reaparr/Reaparr/commit/33c1080fb0108364bf2e7813726f332fe8706063))
* **Web-UI:** Added validation check to prevent adding duplicate connection urls when it already exists for a different server ([18a4d4d](https://github.com/Reaparr/Reaparr/commit/18a4d4d6ab9897d8b27680c8dc1984f4b70823ab))
* **WebAPI:** Added validation endpoint for a server connection url to ensure that it works ([14c3121](https://github.com/Reaparr/Reaparr/commit/14c3121cb180e28fb119cdbf4f5aca30db466cc5))
* **Web-UI:** Added Webstorm Nuxt Debug run profile ([627a85f](https://github.com/Reaparr/Reaparr/commit/627a85fdfe79514c2a209bfe51d1207fdcd74f92))
* **Web-UI:** All dialogs are now much more size responsive and work through the power of CSS grids ([5067225](https://github.com/Reaparr/Reaparr/commit/5067225b5f543e94d2506472a9eb137211a59d65))
* **Web-UI:** Allow the editing and deletion of connections in the server settings ([55b714f](https://github.com/Reaparr/Reaparr/commit/55b714fcca3382c94c0545b93e0da3e1ad67d69f))
* **Web-UI:** Polish the media statistics display in the media overview bar ([fdebd9b](https://github.com/Reaparr/Reaparr/commit/fdebd9b5d90b7a5bcaf7622c5f4a50b67380e94c))
* **Web-UI:** The question if you want to start the setup process is now a dialog pop-up window ([6f42ee9](https://github.com/Reaparr/Reaparr/commit/6f42ee9377cf19ce78d33306d0d4122e498dc78f))
* **Web-UI:** Toggling the media overview type is now saved when going to the home page ([20d9d83](https://github.com/Reaparr/Reaparr/commit/20d9d83958a8601bf268f5fabe8b25d19eb6f6fa))
* **WebAPI:** When a DownloadTask is stopped due to offline server, it will now auto-resume when the server is back-online ([63abda9](https://github.com/Reaparr/Reaparr/commit/63abda9f240395b12e6d6a04ddf55cb6440a2619))


### Performance Improvements

* **WebAPI:** Calculate media list statistics in the back-end before sending it to the front-end ([f521702](https://github.com/Reaparr/Reaparr/commit/f52170245be57f8166c9cd32d2b76501e63fd638))
* **WebAPI:** Further slight improvements to performance with sorting of querying media ([48f3500](https://github.com/Reaparr/Reaparr/commit/48f35004562a1c3f6d044adad6cca1906a0e1eb7))
* **WebAPI:** Improved performance of querying media by projecting entity to DTO and moving the thumbnail url compiling to the front-end ([271d0d0](https://github.com/Reaparr/Reaparr/commit/271d0d0b9393c5b7883da9a2c2e11e779a131017))
* **Web-UI:** the full thumbnail url is now compiled in the front-end since that data is already sent beforehand ([2b9535f](https://github.com/Reaparr/Reaparr/commit/2b9535f87dcf1dee7790024993b3fb743b342ac4))

# [0.24.0](https://github.com/Reaparr/Reaparr/compare/v0.23.2...v0.24.0) (2024-10-26)


### Bug Fixes

* **WebAPI:** Added an IsServerOnline check before picking the next downloadTask to download ([1e9f67f](https://github.com/Reaparr/Reaparr/commit/1e9f67fe78ad1feb13e21ad2b0051824bc5082b0))
* **WebAPI:** Correctly configured CORS to only allow same-origin requests to the server ([e90bfb9](https://github.com/Reaparr/Reaparr/commit/e90bfb9480281d3d9e85ce77e3b0d27571f5a9bc))
* **Web-UI:** Display fallback image when the poster thumbnail cannot be loaded ([dcb77f2](https://github.com/Reaparr/Reaparr/commit/dcb77f2773150a9beb60b670c4cfcce9acfd08dc))
* **WebAPI:** Fix Result.Value exception when accessed in failed mode ([69da8d0](https://github.com/Reaparr/Reaparr/commit/69da8d0b4ae838512922c1dd62a7bca0e4262a21))
* **WebAPI:** Fixed a bug where PlexServers that have the same (local) connections are causing media/libraries to be messed up. These are now filtered out ([c7afef8](https://github.com/Reaparr/Reaparr/commit/c7afef8c16b648fda6947d6cbaef5523e4bf7e4c))
* **WebAPI:** Fixed account data that couldn't be saved when in tokenMode due to validation restrictions ([e34eb5b](https://github.com/Reaparr/Reaparr/commit/e34eb5b1048871ba68e5fbd3058d7f8cb462d510))
* **WebAPI:** Fixed exception when no valid connection could be found and the thumbnail link had to be generated ([2482e12](https://github.com/Reaparr/Reaparr/commit/2482e122ad11d805d2a881b09ae133d773be0eca))
* **Web-UI:** Fixed going back when viewing a tv show to the media overview not loading the last page correctly ([7ebbbb2](https://github.com/Reaparr/Reaparr/commit/7ebbbb2e525400d2c17ae9212794b2d203da74b3))
* **WebAPI:** Fixed incorrect index numbers appearing next to media ([e1b3cf0](https://github.com/Reaparr/Reaparr/commit/e1b3cf07fefebb11d6a8d6810fcb697250da8edd))
* **WebAPI:** Fixed life cycle hooks not being triggered by a container shutdown ([3b6b2bd](https://github.com/Reaparr/Reaparr/commit/3b6b2bd05b26b66eb61539145e24af369248b783))
* **Web-UI:** Fixed missing default media poster when media has no thumbnail ([4bf3ea8](https://github.com/Reaparr/Reaparr/commit/4bf3ea8adbe4ab84df17775d2a4184ab57b32170))
* **WebAPI:** Fixed out or range unix time errors by parsing long from milliseconds instead of seconds ([dd66e9d](https://github.com/Reaparr/Reaparr/commit/dd66e9d4846f1c19e1e3326c5f7079407f9baf22))
* **WebAPI:** Fixed signalR not working due to wrong order of initialization ([bc87ef0](https://github.com/Reaparr/Reaparr/commit/bc87ef026d41c8f70af1a51c1c62650a4a376ae9))
* **Web-UI:** Fixed the download segments value being half-way hidden due to UI cut-off ([d348b27](https://github.com/Reaparr/Reaparr/commit/d348b273bdffa1d2828ae87e671c02cfff617874))
* **WebAPI:** fixed the download task not pausing when not actually downloading ([7f9d287](https://github.com/Reaparr/Reaparr/commit/7f9d28745dcc3006a30cc1b6eabb604918c9449a))
* **Web-UI:** Fixed the highlight effect not showing when sometimes navigating with the alphabet navigation ([087c1de](https://github.com/Reaparr/Reaparr/commit/087c1ded8a9e9c631b49abc6a30bd712bf8c2586))
* **Web-UI:** Fixed the missing styling of the scrollbar in firefox ([3610ccf](https://github.com/Reaparr/Reaparr/commit/3610ccffeb8421b51fff0faef1ceda5162153e98))
* **WebAPI:** fixed the PlexAPI not returning unauthorized error when the token has become invalid ([f3604fb](https://github.com/Reaparr/Reaparr/commit/f3604fb975a564e36696d62139aa0d7bdc837382))
* **WebAPI:** Fixed the sortIndex not set on TvShows when syncing media ([bc1cb79](https://github.com/Reaparr/Reaparr/commit/bc1cb799cccebb874ac905a94d0f0977ef3a4c42))
* **Web-UI:** Folderpaths can now be edited freely even when download tasks are active, changes will now apply to downloadtask that have to start ([fe2d80e](https://github.com/Reaparr/Reaparr/commit/fe2d80ea3f04796a614baf4a8e487295d99de157))
* **WebAPI:** hopeful fix that adress files to always be created as root ([5a03cb6](https://github.com/Reaparr/Reaparr/commit/5a03cb6087af0df3978f62a857e57a10740e153f))
* **WebAPI:** Only a single copy of the server status will now be kept in the database, this makes getting the latest status much easier and any online checks ([8f9dac1](https://github.com/Reaparr/Reaparr/commit/8f9dac165cd2b8bb4e84d87f36312079f47d0443))
* **WebAPI:** Possible fix that should resolve SQLite Error 5: 'database is locked'. by waiting until the database is unlocked ([0c1151a](https://github.com/Reaparr/Reaparr/commit/0c1151a9175b43f600cf631fb66d77c731836dd7))
* **WebAPI:** Quartz crash when database has to be created ([d7e81de](https://github.com/Reaparr/Reaparr/commit/d7e81de36889be0d43115cf5a265deb160ca25ae))
* **Web-UI:** Remove unneeded scrollbar on the page in firefox ([bb81824](https://github.com/Reaparr/Reaparr/commit/bb818246b519548eb361fd55a7bd3a4c5c59d100))
* **WebAPI:** set stj serializer in quartz test setup ([6badce7](https://github.com/Reaparr/Reaparr/commit/6badce74f9bea0f274008dfada9904b1a9ce3ba1))
* **WebAPI:** Some Plex Libraries have some random invalid GUID so were going to save it as a string in the database instead of a GUID ([a6f92c1](https://github.com/Reaparr/Reaparr/commit/a6f92c163d85778dc997cdb58a516aa61dd9ada3))
* **WebAPI:** unset default timeout, this might conflict with CommandTimeout ([b1ba28b](https://github.com/Reaparr/Reaparr/commit/b1ba28b32149356af16bcda032f9f8bf0d7e25db))


### Features

* **Web-UI:** Add tv-show download button on the media poster to quick download ([945e836](https://github.com/Reaparr/Reaparr/commit/945e836a68317f00cd851bc33f44d857b24fa0d0))
* **Web-UI:** Added a search feature to libraries which will search within that library. More general search will come later ([7e573f8](https://github.com/Reaparr/Reaparr/commit/7e573f8ee8482f26289c1b186faf12d67f1710c1))
* **WebAPI:** Added failsafe that shutsdown the container when the database cannot be setup ([55c47af](https://github.com/Reaparr/Reaparr/commit/55c47afc48a341f551a6506a5b1e3f383f2931dd))
* **WebAPI:** Added method to easily mock and set up a httpclient for unit tests ([3f26d93](https://github.com/Reaparr/Reaparr/commit/3f26d939be6ee46abc52f34d572e30a82a44c07f))
* **Web-UI:** Added missing pages for photos and unknown to display that they are not supported yet ([e789ad2](https://github.com/Reaparr/Reaparr/commit/e789ad2521f83778d9b9b38aa5c207d8b92c6019))
* **WebAPI:** Added UNMASKED env variable to unmask sensitive data in the logs ([41ff0ae](https://github.com/Reaparr/Reaparr/commit/41ff0ae90974e6b1c65085f11e92933e011d791b))
* **Web-UI:** keep retrying to reconnect with signalr when connection is lost due to offline back-end ([70ccbf1](https://github.com/Reaparr/Reaparr/commit/70ccbf1a581de3c36e793a4a91704a40cb0a78cc))
* **Web-UI:** keep retrying to reconnect with signalr when connection is lost due to offline back-end ([bd5a0c3](https://github.com/Reaparr/Reaparr/commit/bd5a0c3fe2ac0037cfa7f788cbfc7781c8880f3b))
* **WebAPI:** Plex server status online/offline is now checked every 5 minutes ([c4ccf39](https://github.com/Reaparr/Reaparr/commit/c4ccf39f0128aff456082f4914a503dde2931374))
* **WebAPI:** set auto status checker to 10 minutes ([b5f0308](https://github.com/Reaparr/Reaparr/commit/b5f03089a334f5220d1efaec5168de29578f89a7))
* **Web-UI:** The library media icon will now flash when the library is syncing, stay grey when it has not been synced yet and turned white when it has been synced of its media ([8df1304](https://github.com/Reaparr/Reaparr/commit/8df13047229fd893e9c1a490abd9b26bc5ac5405))


### Performance Improvements

* **Web-UI:** Major navigation performance improvement when using the alphabet navigation to the right ([273eef8](https://github.com/Reaparr/Reaparr/commit/273eef86a915d479f185b2ff947f952e9e2f1403))
* **WebAPI:** minor performance improvements with big databases, stop searching for more media when the media count has been reached ([075aa69](https://github.com/Reaparr/Reaparr/commit/075aa698ba51a0510e745319d2fc1f54296d15d1))
* **WebAPI:** Sorting now happens once when the library media is updated which is then stored as an index, which should be a big performance upgrade and save diskspace ([1676baa](https://github.com/Reaparr/Reaparr/commit/1676baa4e6ed41ffa9aaa8ad7aac6f810a58908a))


### Reverts

* Revert "Update Dockerfile" ([9f2738d](https://github.com/Reaparr/Reaparr/commit/9f2738d02611c9bb14efd1e7310a8b8321615870))

## [0.23.2](https://github.com/Reaparr/Reaparr/compare/v0.23.1...v0.23.2) (2024-10-03)


### Bug Fixes

* **WebAPI:** added retry on timeout to the Plex api client ([baed12d](https://github.com/Reaparr/Reaparr/commit/baed12d5796e89f070c9c36cf4158f1849ae6b09))
* **WebAPI:** remove database transactions when writing media data, this might have been causing locks to the database ([cf641ec](https://github.com/Reaparr/Reaparr/commit/cf641ec748a09f7178b47024575eb0ff7205da44))


### Performance Improvements

* **WebAPI:** Enable sqlite connection pooling and increase the busy time-out to hopefully solve database locks ([1deb3b5](https://github.com/Reaparr/Reaparr/commit/1deb3b57d241cbdf18557528dad9d2551e69ba49))
* **WebAPI:** Greatly increased performance of opening a TvShow ([2567b98](https://github.com/Reaparr/Reaparr/commit/2567b98e7a4a5bc8710271076e515d2203236e0f))

## [0.23.1](https://github.com/Reaparr/Reaparr/compare/v0.23.0...v0.23.1) (2024-10-03)


### Bug Fixes

* **WebAPI:** Fixed exception when syncing certain libraries ([c716bae](https://github.com/Reaparr/Reaparr/commit/c716baeb142475a41ca84ca437266cecf25fbed2))
* **WebAPI:** Fixed movie libraries not syncing ([4eb55f0](https://github.com/Reaparr/Reaparr/commit/4eb55f027fe03fd64b2dd75be30392474b4ab257))
* **Web-UI:** fixed the total steps displayed when refreshing a library to be the correct number based on the library type ([99c1fcd](https://github.com/Reaparr/Reaparr/commit/99c1fcd6fbc332242010a7dbb860ec2711c68da3))
* **Web-UI:** fixed the ugly empty space underneath tv-show posters ([1c7d2bf](https://github.com/Reaparr/Reaparr/commit/1c7d2bf1439378ee2b2743d375d0943a7cb6aa0f))
* **Web-UI:** fixed typecheck errors ([8961da5](https://github.com/Reaparr/Reaparr/commit/8961da54f2205f233d64d13c31c6971889cf0a5a))

# [0.23.0](https://github.com/Reaparr/Reaparr/compare/v0.22.0...v0.23.0) (2024-10-03)


### Bug Fixes

* **Web-UI:** Added better error messages to the refreshing library page ([3029e5d](https://github.com/Reaparr/Reaparr/commit/3029e5deafa463a41585b5e80cc1960a2639575a))
* **WebAPI:** Fixed an issue where certain users could not log in due to serialization issues ([4f3019d](https://github.com/Reaparr/Reaparr/commit/4f3019df20b47fea14cce1a0cd2afffd517f11b3))
* **WebAPI:** Fixed empty PlexLibraries causing errors, being empty is valid ([a69a6e7](https://github.com/Reaparr/Reaparr/commit/a69a6e73c4d8d9bd0a17b3648935d3da46a223bf))
* **WebAPI:** fixed isRefresh always being false when sent in the library progress ([df54fdd](https://github.com/Reaparr/Reaparr/commit/df54fddf8cd76c675f5d4bfe89b3ff9e709816a9))
* **Web-UI:** fixed layout issue in dialogs ([4e1d56f](https://github.com/Reaparr/Reaparr/commit/4e1d56fa0e17f41bbb2bed9a47cc6aab11c5697a))
* **WebAPI:** Fixed several exceptions due to invalid json parse ([0b74ecc](https://github.com/Reaparr/Reaparr/commit/0b74ecc3e0ba53d53225fcc02d5a9407d6ddb9f2))
* **Web-UI:** Fixed typescript errors ([78948b1](https://github.com/Reaparr/Reaparr/commit/78948b15207fcde9c7f3f9c9a6e83dc7fff72fa6))


### Features

* **WebAPI:** Added a time remaining to sync data from the Plex API ([1b3923f](https://github.com/Reaparr/Reaparr/commit/1b3923f84db357e66458b89a125d240813d3152b))
* **Web-UI:** Added countdown to the library refresh page ([551ef8b](https://github.com/Reaparr/Reaparr/commit/551ef8bb6573596f0e893f78a5b6c256413777ee))
* **Web-UI:** Added the steps of the refresh process to the time remaining ([2b8057b](https://github.com/Reaparr/Reaparr/commit/2b8057b8edda53fdc7a90e83cfc125a4ce3465f4))


### Performance Improvements

* **WebAPI:** Big performance improvement on the merging of media data coming from the Plex API ([6154a22](https://github.com/Reaparr/Reaparr/commit/6154a22ed21ddb009369e80f367f243d68d12454))
* **Web-UI:** Huge performance improvement when loading huge libraries, no more crashing UI! ([6c0e7f7](https://github.com/Reaparr/Reaparr/commit/6c0e7f712c98e33d225f34fba1b821bcfc862358))
* **WebAPI:** Major performance improvement of writing tv shows to the database, 20min -> 2 seconds ([00be9d5](https://github.com/Reaparr/Reaparr/commit/00be9d59b7590673af6d8a934a988247fa0741f7))
* **WebAPI:** Start syncing media data  when all connections fora server have been tested ([afc0e21](https://github.com/Reaparr/Reaparr/commit/afc0e210d9b0db0b21c55684b8942505c9297c6a))

# [0.22.0](https://github.com/Reaparr/Reaparr/compare/v0.21.0...v0.22.0) (2024-09-30)


### Bug Fixes

* **WebAPI:** Added ways to catch exceptions from Plex.SDK ([21b4e2d](https://github.com/Reaparr/Reaparr/commit/21b4e2dfe5e24bbc6047cac8343fcb8d06115535))
* **Web-UI:** corrected spacing ([3e98ff4](https://github.com/Reaparr/Reaparr/commit/3e98ff4c0ddb783d8cc9665f20130472d5d78916))
* **Web-UI:** corrected vertical alignment of the title and media icon in the details dialog ([7350f87](https://github.com/Reaparr/Reaparr/commit/7350f87107f8a42c228bf0fb099e7a74f9819ae4))
* **WebAPI:** Fix full windows path names being used as a filename for media files ([a51d078](https://github.com/Reaparr/Reaparr/commit/a51d078baf2ba521dc39b6c7f464399d6e446f18))
* **WebAPI:** Fix minimum logLevel in serilog not being honored ([c039973](https://github.com/Reaparr/Reaparr/commit/c039973670897af3ddb31ed096234b7df1ce6b35))
* **WebAPI:** Fixed an issue where a PlexServer could time-out because Reaparr requested too much data at once, this is now in batches of 500tv shows per request ([59e0e07](https://github.com/Reaparr/Reaparr/commit/59e0e07b4ea2ed32b5bfa3831225242cfaf9ca13))
* **WebAPI:** Fixed default destination for libraries not being able to change from the UI ([a8aaea2](https://github.com/Reaparr/Reaparr/commit/a8aaea2145794843ee2bd78c8ffed5fda5168c48))
* **WebAPI:** Fixed exceptions not catched correctly when interacting with the Plex API SDK ([c2c5e91](https://github.com/Reaparr/Reaparr/commit/c2c5e914542e4fd6629ddcdee320f3ada2e199d6))
* **Web-UI:** fixed homepage alignment ([dde11ce](https://github.com/Reaparr/Reaparr/commit/dde11cef245f098b6df1f728e30f89e99113ccd1))
* **WebAPI:** fixed missing destination and download path from the download task details dialog ([c0afb3f](https://github.com/Reaparr/Reaparr/commit/c0afb3f9a5b598e9a8d594205f46ec8d16768092))
* **Web-UI:** Fixed missing translations for the download status and columns of various ui ([4567ed7](https://github.com/Reaparr/Reaparr/commit/4567ed720b91f29af8a6ff4fc89819464c490406))
* **WebAPI:** fixed the downdload queue breaking when repeatly pausing and resuming ([a2d277d](https://github.com/Reaparr/Reaparr/commit/a2d277dba75a97aa63604042952aa1f56cc23b64))
* **WebAPI:** Fixed the download commands not working when clicked on the parent, works for pause and stop now ([c5456bb](https://github.com/Reaparr/Reaparr/commit/c5456bbe55a049f52e45a01f35c8cd365aa85871))
* **WebAPI:** Fixed the download commands not working when clicked on the parent, works for start and resume now ([7925f62](https://github.com/Reaparr/Reaparr/commit/7925f623683deb3544f8ae0f72041309fff957c7))
* **WebAPI:** Fixed the download progress not resetting when a download task is stopped and the files are deleted ([87ad153](https://github.com/Reaparr/Reaparr/commit/87ad153afff9c95b81b706a9c77fb078e6600f45))
* **WebAPI:** Fixed the incorrect and slow progress updates from refreshing a library ([eaa54de](https://github.com/Reaparr/Reaparr/commit/eaa54deb94c645fce29956886e68f4fad9664b58))
* **Web-UI:** Fixed the incorrect display of connection text when testing a connection ([97e4d75](https://github.com/Reaparr/Reaparr/commit/97e4d75311632a0f2530a592c1df0c813839b1c2))
* **Web-UI:** Fixed the library bar with the refresh button being hidden when the library is empty ([0d32285](https://github.com/Reaparr/Reaparr/commit/0d3228520d0319fe92adf2bbee01836621e7e81f))
* **WebAPI:** Fixed the LOG_LEVEL env variablenot being respected for the backend logging ([238e50c](https://github.com/Reaparr/Reaparr/commit/238e50cf33fcaf28334a922000fb840e2bde799a))
* **Web-UI:** Fixed type errors ([520c2d7](https://github.com/Reaparr/Reaparr/commit/520c2d7d2d8cb6851816c782c36802cd751458da))
* **Web-UI:** Fixed type errors ([36b7131](https://github.com/Reaparr/Reaparr/commit/36b713187d6a14903429366f7cbe9b273f238c0b))
* **Web-UI:** fixed typecheck test ([8356c71](https://github.com/Reaparr/Reaparr/commit/8356c7132fcaab2feedc79232b6e865ec56ff216))
* **Web-UI:** fixed wrong translation in the download table column header ([b90be63](https://github.com/Reaparr/Reaparr/commit/b90be634ab6a6f1e6160103387def0e0e64dbe54))
* **Web-UI:** Made the title inside the refresh accounts menu more clear ([f9614d0](https://github.com/Reaparr/Reaparr/commit/f9614d007b5e3eaa38f828db116c7d5160e535b4))


### Features

* **WebAPI:** Added download task log endpoint ([dfffc47](https://github.com/Reaparr/Reaparr/commit/dfffc4740e16f7bf3426b68a0bd0cd21b34624a3))
* **Web-UI:** Added download task logs to the UI, see the details button on a download row and then click logs ([31edebd](https://github.com/Reaparr/Reaparr/commit/31edebda3c346fac5f5fe6a89eca728ef6d3ba63))


### Reverts

* **Web-UI:** hide search bar again until it's ready ([918fbc5](https://github.com/Reaparr/Reaparr/commit/918fbc5bac64a83f88f611b28832c8f5cb95a5ef))

# [0.21.0](https://github.com/Reaparr/Reaparr/compare/v0.20.0...v0.21.0) (2024-08-17)


### Bug Fixes

* **WebAPI:** Added missing FileMergeJob Type to JobTypes ([d5daea5](https://github.com/Reaparr/Reaparr/commit/d5daea5144a0c5944cf7b04ba458e201a91714f7))
* **Web-UI:** Fixed a PlexAccount not updating correctly in the UI ([e2b7abf](https://github.com/Reaparr/Reaparr/commit/e2b7abf9c96ecf12c2d3a33606f9cdedf156e21f))
* **WebAPI:** Fixed incorrect method of creating a Guid ([0062c2b](https://github.com/Reaparr/Reaparr/commit/0062c2b9e9b2338380c7f0ff601978d1475e7539))
* **WebAPI:** Fixed PlexLibraries incorrectly updating causing some to be missing ([3111183](https://github.com/Reaparr/Reaparr/commit/311118341f2714896bbffbf0752b4ce1ddbcbc30))
* **Web-UI:** Fixed the language flags being inconsistent ([0eee59e](https://github.com/Reaparr/Reaparr/commit/0eee59ef2094d8d1c665f5c04632d3b066bf51ca))
* **WebAPI:** Fixed the missing plexLibrary problem and the lack of Plexmedia ([1f64be2](https://github.com/Reaparr/Reaparr/commit/1f64be2db4f5654d5aad013167906e90a9c8676a))
* **WebAPI:** Fixed the PlexAccountId getting lost when validating ([7b9bc16](https://github.com/Reaparr/Reaparr/commit/7b9bc1626be89913e4ec9731658e72f674994b0b))
* **Web-UI:** Pre-translate missing translations for German and French ([fc1859c](https://github.com/Reaparr/Reaparr/commit/fc1859cdf299fdd9f997af3af3bd5d921fa92a35))


### Features

* **Web-UI:** Added Language Select to the setup page ([87d1287](https://github.com/Reaparr/Reaparr/commit/87d1287b396841adf3778b5e1db84b1e28efcc92))
* **Web-UI:** Added Polish language into babel-edit save file ([4ad23c8](https://github.com/Reaparr/Reaparr/commit/4ad23c8344d2f3c2b6f3dcef812e2636996f96c6))
* **Web-UI:** Added Polish language option ([d9ae110](https://github.com/Reaparr/Reaparr/commit/d9ae1108a0696b450293ca54d6f53049f41c739c))
* **Web-UI:** Disabling a PlexAccount will no also hide PlexServers from the sidebar when there are no accounts that have access anymore ([6a9dec3](https://github.com/Reaparr/Reaparr/commit/6a9dec3bcc890c904dcc99f357068b68bf21d572))

# [0.20.0](https://github.com/Reaparr/Reaparr/compare/v0.19.1...v0.20.0) (2024-08-12)


### Bug Fixes

* **WebAPI:** Fixed an issue where connections to PlexServer where not synced correctly with the database ([5bbc1d0](https://github.com/Reaparr/Reaparr/commit/5bbc1d025b429c5bce318259888845e7317a07b3))
* **Web-UI:** Fixed the percentages displayed being 100 times to high ([820b78a](https://github.com/Reaparr/Reaparr/commit/820b78a4fa3192ef4fbf14448585341c903b5e44))


### Features

* **Web-UI:** Better sort the Plex server connections when they are displayed ([bb031f8](https://github.com/Reaparr/Reaparr/commit/bb031f81681412f83745f275924f1f9249db9c2a))
* **WebAPI:** Hiding a PlexServer will now also disable it from use when executing operations ([5ff8796](https://github.com/Reaparr/Reaparr/commit/5ff8796ad3e4127f67ec15347212dbf4389028af))

## [0.19.1](https://github.com/Reaparr/Reaparr/compare/v0.19.0...v0.19.1) (2024-08-11)


### Bug Fixes

* **WebAPI:** Fixed a bug where the verification of MFA enabled accounts did not pop-up ([aa3c62c](https://github.com/Reaparr/Reaparr/commit/aa3c62caa6e8b9edb8cef8bbb9bcf8ecf10757db))

# [0.19.0](https://github.com/Reaparr/Reaparr/compare/v0.18.0...v0.19.0) (2024-08-10)


### Bug Fixes

* **WebAPI:** Fixed 401 errors not being returned from api endpoints ([8e76e03](https://github.com/Reaparr/Reaparr/commit/8e76e03fa7655d21d0cba329e070926f88dd4c6e))
* **WebAPI:** Fixed client devices being seen as a server, this is now checked and clients should not be added anymore ([9d576db](https://github.com/Reaparr/Reaparr/commit/9d576dbc1a8a77dc47f0d965c16cbdcc4de7cf17))
* **WebAPI:** Fixed the library metadata not being updated when syncing media ([e285ede](https://github.com/Reaparr/Reaparr/commit/e285edeedbef71a36eae3556d9c11de9dc0f2089))
* **Web-UI:** Made the url column for the check connections dialog wider ([286ca8a](https://github.com/Reaparr/Reaparr/commit/286ca8a91f66a9939dbfb7f7c22a7b233a485003))


### Features

* **Web-UI:** An plex.tv auth token can now be directly added in a account creation screen to avoid having to register with an username and password ([bff6ba4](https://github.com/Reaparr/Reaparr/commit/bff6ba4a0221d1839f166d5dc7ddc651b59d9672))
* **Web-UI:** Display the invalid token dialog when an invalid token has been given ([5d258df](https://github.com/Reaparr/Reaparr/commit/5d258df88438721af8309f5518eb8945614e0d39))

# [0.18.0](https://github.com/Reaparr/Reaparr/compare/v0.17.0...v0.18.0) (2024-08-09)


### Bug Fixes

* **Web-UI:** Cleanup the headers that were to big ([a576647](https://github.com/Reaparr/Reaparr/commit/a5766471ffe3587772642163ab22cb54d98a6752))
* **WebAPI:** Fixed a crash during library syncing where dupplicate keys were created in media ([fe13f2b](https://github.com/Reaparr/Reaparr/commit/fe13f2bb61891ae1f7bd31eb3d1ea92d74818729))
* **Web-UI:** Fixed broken percentage display due to missing translation ([9aa3167](https://github.com/Reaparr/Reaparr/commit/9aa3167e2c3056483a8d2403742a2efd7b1b284f))
* **Web-UI:** Fixed Cypress pathing by re setting the baseUrl ([bafe90d](https://github.com/Reaparr/Reaparr/commit/bafe90d6bfd5ec1a886146bbd1c7132dddc9f140))
* **Web-UI:** Fixed percentage that was 10000% ([58c0c15](https://github.com/Reaparr/Reaparr/commit/58c0c15b94e3040e41a4576f2ed6a5efc8b1cdb2))
* Fixed the duration of media beind incorrectly displayed due to milliseconds being treated as seconds ([78989a8](https://github.com/Reaparr/Reaparr/commit/78989a8955887a4132a60b3e3eb6cdfec8df2ef7))
* **WebAPI:** Fixed the library not being marked as synced, thus syncing media needlessly when there were no changes ([8a6cc00](https://github.com/Reaparr/Reaparr/commit/8a6cc00c6b85c981520c154ce363d565340db821))
* **Web-UI:** Fixed the missing server media sync progress bar when media is syncing ([5338729](https://github.com/Reaparr/Reaparr/commit/533872962c20fd232b536f549c80e7912480c3fd))
* **Web-UI:** Fixed warnings about unused props on QStatus ([dfae4b7](https://github.com/Reaparr/Reaparr/commit/dfae4b70e9e4771877968de5dae930b02d867125))


### Features

* **WebAPI:** Added places where a notification is sent to the front-end when data in the back-end is updated ([7c9bcda](https://github.com/Reaparr/Reaparr/commit/7c9bcdaa445f95355bc8027a590d2f8dd9ddd380))
* **WebAPI:** Store additional connections per plex server to allow plex.direct connections when a server has limited connectivity ([4b2f13c](https://github.com/Reaparr/Reaparr/commit/4b2f13ce14af2958ac744809f72a79c9e48156fe))


### Performance Improvements

* **WebAPI:** Refactored the RefreshLibraryAccessCommand to do multiple servers in parrallel ([6925dec](https://github.com/Reaparr/Reaparr/commit/6925decc81da63803a4d3fff5353a7a3e1220eb8))

# [0.18.0](https://github.com/Reaparr/Reaparr/compare/v0.17.0...v0.18.0) (2024-08-09)


### Bug Fixes

* **Web-UI:** Cleanup the headers that were to big ([a576647](https://github.com/Reaparr/Reaparr/commit/a5766471ffe3587772642163ab22cb54d98a6752))
* **WebAPI:** Fixed a crash during library syncing where dupplicate keys were created in media ([fe13f2b](https://github.com/Reaparr/Reaparr/commit/fe13f2bb61891ae1f7bd31eb3d1ea92d74818729))
* **Web-UI:** Fixed broken percentage display due to missing translation ([9aa3167](https://github.com/Reaparr/Reaparr/commit/9aa3167e2c3056483a8d2403742a2efd7b1b284f))
* **Web-UI:** Fixed Cypress pathing by re setting the baseUrl ([bafe90d](https://github.com/Reaparr/Reaparr/commit/bafe90d6bfd5ec1a886146bbd1c7132dddc9f140))
* **Web-UI:** Fixed percentage that was 10000% ([58c0c15](https://github.com/Reaparr/Reaparr/commit/58c0c15b94e3040e41a4576f2ed6a5efc8b1cdb2))
* Fixed the duration of media beind incorrectly displayed due to milliseconds being treated as seconds ([78989a8](https://github.com/Reaparr/Reaparr/commit/78989a8955887a4132a60b3e3eb6cdfec8df2ef7))
* **WebAPI:** Fixed the library not being marked as synced, thus syncing media needlessly when there were no changes ([8a6cc00](https://github.com/Reaparr/Reaparr/commit/8a6cc00c6b85c981520c154ce363d565340db821))
* **Web-UI:** Fixed the missing server media sync progress bar when media is syncing ([5338729](https://github.com/Reaparr/Reaparr/commit/533872962c20fd232b536f549c80e7912480c3fd))
* **Web-UI:** Fixed warnings about unused props on QStatus ([dfae4b7](https://github.com/Reaparr/Reaparr/commit/dfae4b70e9e4771877968de5dae930b02d867125))


### Features

* **WebAPI:** Added places where a notification is sent to the front-end when data in the back-end is updated ([7c9bcda](https://github.com/Reaparr/Reaparr/commit/7c9bcdaa445f95355bc8027a590d2f8dd9ddd380))
* **WebAPI:** Store additional connections per plex server to allow plex.direct connections when a server has limited connectivity ([4b2f13c](https://github.com/Reaparr/Reaparr/commit/4b2f13ce14af2958ac744809f72a79c9e48156fe))


### Performance Improvements

* **WebAPI:** Refactored the RefreshLibraryAccessCommand to do multiple servers in parrallel ([6925dec](https://github.com/Reaparr/Reaparr/commit/6925decc81da63803a4d3fff5353a7a3e1220eb8))

# [0.17.0](https://github.com/Reaparr/Reaparr/compare/v0.16.0...v0.17.0) (2024-08-06)


### Features

* Added new Reaparr logo with space around it ([8dbefaf](https://github.com/Reaparr/Reaparr/commit/8dbefaf9ac0c1285dda188710fb012693a8fde0f))

# [0.17.0](https://github.com/Reaparr/Reaparr/compare/v0.16.0...v0.17.0) (2024-08-06)


### Features

* Added new Reaparr logo with space around it ([8dbefaf](https://github.com/Reaparr/Reaparr/commit/8dbefaf9ac0c1285dda188710fb012693a8fde0f))

# [0.16.0](https://github.com/Reaparr/Reaparr/compare/v0.15.0...v0.16.0) (2024-08-02)


### Bug Fixes

* **Web-UI:** A server can now be hidden from the server sidebar by opening the server dialog and clicking hide ([8f45d65](https://github.com/Reaparr/Reaparr/commit/8f45d652f185dc022f80739dfa8fa412e5b5690f))
* **WebAPI:** Fixed a bug where if a authtoken failed to be retrieved then it would crash the media call ([c8f8a44](https://github.com/Reaparr/Reaparr/commit/c8f8a44fc09b84acac11ebab00be75a59dfb14ff))
* **WebAPI:** Fixed an issue where seperate injected settingsmodules were not reactive to the parent usersettings ([d54e5d9](https://github.com/Reaparr/Reaparr/commit/d54e5d9a9e7e6ef21f81f277321958924e397052))
* **Web-UI:** Fixed the download table selectAll checkbox not selecting its children ([8dd200b](https://github.com/Reaparr/Reaparr/commit/8dd200b68de7e3acf5d4eef38fc4e1d25280383d))
* **Web-UI:** Typecheck errors fix ([382bb9d](https://github.com/Reaparr/Reaparr/commit/382bb9d0fc5fc44cd9381624ceffbd308eb2864c))


### Features

* add hide/unhide server functionality in UI settings ([47b0862](https://github.com/Reaparr/Reaparr/commit/47b08626eda073855491838ff7692f4de841885c))
* **WebAPI:** Added an endpoint to hide a server from view ([10c2149](https://github.com/Reaparr/Reaparr/commit/10c2149c15c97d45442ea2c6fafd4b122fa52ece))
* **Web-UI:** Migrated prettier config to eslint ([63c7dce](https://github.com/Reaparr/Reaparr/commit/63c7dcec802855d495ddd92bba3c343a2fa5b699))


### Performance Improvements

* **WebAPI:** Made the instantiation of JsonSerializerOptions more performanat by reusing instances ([5780b39](https://github.com/Reaparr/Reaparr/commit/5780b39783d91ca5770725b4dfe1fe0566b4b1d4))

# [0.15.0](https://github.com/Reaparr/Reaparr/compare/v0.14.0...v0.15.0) (2024-07-29)


### Bug Fixes

* **WebAPI:** Added FluentValidation validator to the GenerateDownloadTaskHandlers ([fd8f52b](https://github.com/Reaparr/Reaparr/commit/fd8f52b1a97163ce678edaeb1174947b5644dbd6))
* **WebAPI:** Added migration for deleting the Data total property ([9bc82d4](https://github.com/Reaparr/Reaparr/commit/9bc82d4a1233a408b03e6259fcba5af763b72309))
* **Translations:** Added missing translations for the download details dialog ([b97cf8e](https://github.com/Reaparr/Reaparr/commit/b97cf8e6982cbb7efe38ca240866d11e19c47745))
* **Web-UI:** Added type to imports and fixed Primevue import ([dac5740](https://github.com/Reaparr/Reaparr/commit/dac574073408115ccf5362c6b52c94019d5fae0e))
* **WebAPI:** Allow an id to be set when creating a PlexAccount, this will now be set to 0 ([621ab66](https://github.com/Reaparr/Reaparr/commit/621ab66dbc6466f3ef4e140b80ef3d06020c0040))
* **Web-UI:** Disabled dark-mode toggle as the light theme is too broken ([98d06c7](https://github.com/Reaparr/Reaparr/commit/98d06c7b72ee5f5bdfc4bdee1f99621ab8e27546))
* **WebAPI:** Fix the active account access refresh ([627c27e](https://github.com/Reaparr/Reaparr/commit/627c27e24d7744bffaa8e6e389d782cb6357e86d))
* **Web-UI:** Fixed "this" in the various Pinia stores instead of correct actions/getters reference ([47f479e](https://github.com/Reaparr/Reaparr/commit/47f479e969d336dbe3bb06bb1e2748f5f0a33912))
* **Web-UI:** Fixed an extra scrollbar appearing ([25e48bc](https://github.com/Reaparr/Reaparr/commit/25e48bce0192eadfc315f0d596f322d5381ef42a))
* **WebAPI:** Fixed an issue where an invalid PlexServer token would not lead to an error state in a download ([9cae79b](https://github.com/Reaparr/Reaparr/commit/9cae79b8a3e29744f19e082b3e0e7bfa7adabefc))
* **Web-UI:** Fixed an issue where the folderPath could not be confirmed in the DirectoryBrowser ([5a1e571](https://github.com/Reaparr/Reaparr/commit/5a1e5718b6135707d35f1eb18ebd22c89b4923c2))
* **WebAPI:** Fixed an issue where UpdateDownloadProgress could update DownloadProgress of entities that do not have those properties in the database scheme ([db76f0f](https://github.com/Reaparr/Reaparr/commit/db76f0f09a5931bce773aaa163cc26ef7d24c41b))
* **Web-UI:** Fixed bug in mock data generation ([fc52a60](https://github.com/Reaparr/Reaparr/commit/fc52a60ce0bb85249d3709823df9ab626dfc9357))
* **Web-UI:** Fixed color styling of PrimeVue elements ([c993078](https://github.com/Reaparr/Reaparr/commit/c9930780d8f78d9fd01b03e18606482c36263d03))
* **Web-UI:** Fixed console error: Failed to load module script: Expected a JavaScript module script but the server responded with a MIME type of "text/html". Strict MIME type checking is enforced for module scripts per HTML spec. ([54accf7](https://github.com/Reaparr/Reaparr/commit/54accf7f40dd2741e9d2774cc49439ae70c615ef))
* **WebAPI:** Fixed conversion error in the JobStatusUpdateMapper ([a3b9500](https://github.com/Reaparr/Reaparr/commit/a3b95000adc4056d15862f5e6f6d7238f4172b22))
* **WebAPI:** Fixed DbContext error where the same context could be used while it was already in use by adding DownloadTaskWorkerLogNotification ([a6bfc84](https://github.com/Reaparr/Reaparr/commit/a6bfc84fad19a23b83808b2a0779e83a95aecbf4))
* **WebAPI:** Fixed DownloadPreviewMapper to work with query projection ([341ecc6](https://github.com/Reaparr/Reaparr/commit/341ecc6112c18aaed8712f420366530d603a6552))
* **WebAPI:** Fixed DownloadQueue repicking the same downloadTask when there are only DownloadFinished ([77c52f0](https://github.com/Reaparr/Reaparr/commit/77c52f0eb479b65ffafa73806b7191e845a6cdbb))
* **WebAPI:** Fixed endpoint exception ([6aa66a5](https://github.com/Reaparr/Reaparr/commit/6aa66a53f708444af0656371fdf739255fd8e099))
* **WebAPI:** Fixed enums being sent as integers instead of strings ([1185912](https://github.com/Reaparr/Reaparr/commit/1185912540d421b7ef7c3f173b25961fb002bb2c))
* **Web-UI:** Fixed error "Error: SyntaxError: Unexpected token 'export' " by adding "type="module"" ([9402322](https://github.com/Reaparr/Reaparr/commit/94023226f82513318009cb9e6a443ec72ecf501f))
* **WebAPI:** Fixed false postive for an username already in use ([3c7bd7d](https://github.com/Reaparr/Reaparr/commit/3c7bd7d47b850ae6c1059313161ce8cd3967c395))
* **WebAPI:** Fixed folderPath not saving correctly due to request validation ([cd06599](https://github.com/Reaparr/Reaparr/commit/cd065993f4c07a9d26c8edb9355bf3d531a196da))
* **WebAPI:** Fixed Integration tests boot due to WebAppication start process changing ([4525cd8](https://github.com/Reaparr/Reaparr/commit/4525cd8ce4b1cc29268d67a497e18f9d524b3b96))
* **WebAPI:** Fixed integration tests ([71218d4](https://github.com/Reaparr/Reaparr/commit/71218d496cd7bf9f2cbba9901e104020c78c7064))
* **WebAPI:** Fixed mapping issues when sending DownloadTasksDTO's to the front-end ([513b364](https://github.com/Reaparr/Reaparr/commit/513b364322e4fac7646fe5616036558181a37db1))
* **WebAPI:** Fixed missing sort title, now every piece of media will always have a sort title ([d9085ff](https://github.com/Reaparr/Reaparr/commit/d9085ff52a246bebc7421d2ccf5a021090d69dc0))
* **WebAPI:** Fixed missing Title and FullTitle for DownloadTaskFiles ([21ea4ac](https://github.com/Reaparr/Reaparr/commit/21ea4ac84564727ee57fb94d63d12df89a9c3ec1))
* **WebAPI:** Fixed old reference in dockerfile ([87ae521](https://github.com/Reaparr/Reaparr/commit/87ae5216bb16119947c7875e5dde5b9f959f7e15))
* **WebAPI:** Fixed old reference in unit test solution file to DownloadManager ([db3d3b5](https://github.com/Reaparr/Reaparr/commit/db3d3b5858c6ea9763eb7b21ec37e875b628e1a7))
* **WebAPI:** Fixed open api spec signatures of several endpoints ([5c4ef1f](https://github.com/Reaparr/Reaparr/commit/5c4ef1f5fb9508b2ec4be411f8bc01da0c40f353))
* **WebAPI:** Fixed parent DownloadTasks status update not being set ([e94f48d](https://github.com/Reaparr/Reaparr/commit/e94f48d2d12f462afa9fb5ef877c75c2855bfdce))
* **WebAPI:** Fixed plex account data not being cleaned up when the account is deleted ([aa0d04b](https://github.com/Reaparr/Reaparr/commit/aa0d04bb794b2706bf44d8bf85a064efd10f1619))
* **WebAPI:** Fixed PlexLibraryMapper mapping errors ([6803926](https://github.com/Reaparr/Reaparr/commit/68039262fd0143b41757b381a21b9a74c3fca6ec))
* **WebAPI:** Fixed possible null reference exception when refreshing a library media ([4e5b5b6](https://github.com/Reaparr/Reaparr/commit/4e5b5b601824e99248f3d74f829e82b75a6f11a9))
* **WebAPI:** Fixed several config issues in relation to fastendpoints and swagger ([b47ab1c](https://github.com/Reaparr/Reaparr/commit/b47ab1ceed02764b9f237b04c5f7404ef822adb9))
* **Web-UI:** Fixed the add button misalignment when adding a new FolderPath ([180c97d](https://github.com/Reaparr/Reaparr/commit/180c97d0a6fed81c079e4e07d677cdc90842e6d1))
* **Web-UI:** Fixed the alphabet navigation to displaying the correct letters based on the displayed media ([3453660](https://github.com/Reaparr/Reaparr/commit/3453660ff64259f2548904c2db2c568dde018799))
* **WebAPI:** Fixed the autofac registration for IReaparrBbContext ([9f9c7dd](https://github.com/Reaparr/Reaparr/commit/9f9c7dd9d0bd87e7d6656d577b9b6d9d96b6d772))
* **Web-UI:** Fixed the check server status button to check all connection at once ([c885fc9](https://github.com/Reaparr/Reaparr/commit/c885fc9fc4be249fd2d87bc4aca2eeb63d0e2943))
* **WebAPI:** Fixed the DbContext nog being available in Auto mock during unit testing ([ad2ad80](https://github.com/Reaparr/Reaparr/commit/ad2ad807fb4306f5594c74a44e6f1de75f3312d7))
* **WebAPI:** Fixed the delayed api call when setting up an account ([8bac31e](https://github.com/Reaparr/Reaparr/commit/8bac31e85081e0dfb41f343f641eeb17334f4f4e))
* **Web-UI:** Fixed the download bar commands not working with the selected downloadtasks in the downloadTable ([bc336ae](https://github.com/Reaparr/Reaparr/commit/bc336ae19b4af090ce581aebdd0567eec90c21d2))
* **Web-UI:** Fixed the download details dialog not opening when there are errors ([f519526](https://github.com/Reaparr/Reaparr/commit/f51952636be46d1f706f16ad8461f032b7bd1738))
* **WebAPI:** Fixed the download restart command not working ([e62b8e9](https://github.com/Reaparr/Reaparr/commit/e62b8e98b1c05b58ca14bf6c111c4b7b4fb3336b))
* **WebAPI:** Fixed the DownloadKey mapper ([8581325](https://github.com/Reaparr/Reaparr/commit/8581325aac9948b85756a3b6013ea28b9a930721))
* **WebAPI:** Fixed the DownloadTasks not being ordered by CreatedAt ([91e0b8b](https://github.com/Reaparr/Reaparr/commit/91e0b8bcbc231a90770fc64b31be5e9be14c182f))
* **WebAPI:** Fixed the DownloadWorkerTasks not registered correctly under DownloadTasks ([b1cc46b](https://github.com/Reaparr/Reaparr/commit/b1cc46b7c05ecc73d970baccee5bb68d40039007))
* **Web-UI:** Fixed the file size not taking localization into account ([05bdd5a](https://github.com/Reaparr/Reaparr/commit/05bdd5a738727485bb674c4061a48ce839375bd1))
* **WebAPI:** Fixed the FullThumbUrl to be a valid link ([97b7269](https://github.com/Reaparr/Reaparr/commit/97b7269b8a9afcb2a0610dfec0cfdac2b344563a))
* **WebAPI:** Fixed the FullThumbUrl to be a valid link ([1c0ae22](https://github.com/Reaparr/Reaparr/commit/1c0ae22d2f72a9467fd7d951b019742abfbf55d1))
* **Web-UI:** Fixed the generated plexAccount test data not being returned ([dfa6bac](https://github.com/Reaparr/Reaparr/commit/dfa6bac03c4b427dc24c7254757b2ef4f7787fb4))
* **WebAPI:** Fixed the incorrect JobStatus being sent to the front-end when creating an PlexAccount ([b48fa60](https://github.com/Reaparr/Reaparr/commit/b48fa6049ff49b0da1e8e755c394d0e77d25816f))
* **Web-UI:** Fixed the incorrect server name being displayed in the check server connection dialog ([e9fa27e](https://github.com/Reaparr/Reaparr/commit/e9fa27eb22e1d7d6dbd19728b7057fcb1835f335))
* **Web-UI:** Fixed the load transition when the page hydration happens to ensure we don't give users seizure attacks ([500d0eb](https://github.com/Reaparr/Reaparr/commit/500d0eb199c5e78f3b3b4c0fc160079d78780d7a))
* **Web-UI:** Fixed the media image in detail view not requesting the image directly from the PlexServer ([b5b9ca0](https://github.com/Reaparr/Reaparr/commit/b5b9ca089b73f6494d724e94e53a32d386356925))
* **WebAPI:** Fixed the missing ThumbUrls from tvshows when requested ([145359f](https://github.com/Reaparr/Reaparr/commit/145359f6ec233ba7901af90abe983f1364e5782d))
* **WebAPI:** Fixed the missing types in SignalR swagger generation ([2d91d7e](https://github.com/Reaparr/Reaparr/commit/2d91d7e635403b78ad7d3665771a381c075a2cfb))
* **WebAPI:** Fixed the parent download ETA not displaying ([1692796](https://github.com/Reaparr/Reaparr/commit/16927962d6dcfd03931d1ac4071f62ca298c07df))
* **Web-UI:** Fixed the percentage in the download progress bar not being rounded to 2 decimals ([2fa6591](https://github.com/Reaparr/Reaparr/commit/2fa65916ce917c4859a098bb562d653ef19ea94e))
* **WebAPI:** Fixed the PlexLibraries media not loading in the front-end ([d079843](https://github.com/Reaparr/Reaparr/commit/d079843f0d35346ed72a25d596ecc72c657532e4))
* **Web-UI:** Fixed the preferred server connection selection not being visible in the plex server settings ([dcb325a](https://github.com/Reaparr/Reaparr/commit/dcb325a012e197cd430b378ef0a1ca9597626e24))
* **WebAPI:** Fixed the refreshing of tvshow media libraries not storing the data correctly on update ([eb45e33](https://github.com/Reaparr/Reaparr/commit/eb45e33838dd44fd3f5a892d5960c977032f1e9c))
* **Web-UI:** Fixed the scrollbar always appearing on QPage component ([fe969a1](https://github.com/Reaparr/Reaparr/commit/fe969a11cd0b972e54ee02ec42152ff8048e9a50))
* **Web-UI:** Fixed the scrolling issue where the page content went underneath the top bar of the page ([34a704d](https://github.com/Reaparr/Reaparr/commit/34a704dcfa810b04c7ad6ddfbc8fba622c70ae25))
* **Web-UI:** Fixed the server and library name not being masked in the media overview bar ([8853a65](https://github.com/Reaparr/Reaparr/commit/8853a65255324aa29e9fcf1c6ccbac7677d5a8f2))
* **Web-UI:** Fixed the server connections check not showing up when a PlexAccount is setup. ([4443e0b](https://github.com/Reaparr/Reaparr/commit/4443e0b63b6807209eb39abc0e29859007b9601a))
* **WebAPI:** Fixed the server status check to be 5 seconds instead of 10 seconds ([c7578ea](https://github.com/Reaparr/Reaparr/commit/c7578ea2becdfad65d876424c00cb86cf176672e))
* **WebAPI:** Fixed the usage of DownloadTaskKey when doing a FileTask query ([d256364](https://github.com/Reaparr/Reaparr/commit/d256364f0ad953ecce6169a2730dd37c02821268))
* **Web-UI:** Fixed the vertical outline of the server status icon ([c03654c](https://github.com/Reaparr/Reaparr/commit/c03654c3b9cc272f9a2755c7e1946c042f31cbe3))
* **Web-UI:** Fixed typescript errors ([8e8bf9f](https://github.com/Reaparr/Reaparr/commit/8e8bf9f0ae7d08feb13f04413a4211e30def8a9a))
* **Web-UI:** Fixed typescript errors ([fb7e884](https://github.com/Reaparr/Reaparr/commit/fb7e8848848e5a1d1329509e80264fe9fe57beb3))
* **Web-UI:** Fixed typescript errors ([6974205](https://github.com/Reaparr/Reaparr/commit/6974205eceb4484e3520c4426ed271665447531a))
* **WebAPI:** Fixed unit tests ([a83d245](https://github.com/Reaparr/Reaparr/commit/a83d245e186395a853369591249af3888f021a0b))
* **Web-UI:** Fixed Vue warning about missing prop in FolderPathsOverview.vue ([87e6d50](https://github.com/Reaparr/Reaparr/commit/87e6d50417e815bc22a8f38f95c09c87e702d124))
* **WebAPI:** Improved the unique number generator such that it is now guaranteed to generate an unique number ([1223d05](https://github.com/Reaparr/Reaparr/commit/1223d05a4800e31454a451aebeee30d238848d4d))
* **Cypress:** Increased the timeout of the page load wait due to the new way Reaparr loads by sending the page earlier, which triggers the countdown earlier ([47efdc9](https://github.com/Reaparr/Reaparr/commit/47efdc98f1702eb3d66641e08996e1e1016437c4))
* **WebAPI:** Reimplemented the restart of a DownloadTask ([1e91e11](https://github.com/Reaparr/Reaparr/commit/1e91e118ebe861021f5b0d94c6454bde6df54311))
* **Web-UI:** Removed IMediaOverviewBus as it caused building errors and it wan't used anymore ([0077edc](https://github.com/Reaparr/Reaparr/commit/0077edc23d5713b0a1051e7a78ffd3e90676d0e6))
* **Web-UI:** Removed unused InspectPlexServerByPlexAccountIdJob ([baa3bd1](https://github.com/Reaparr/Reaparr/commit/baa3bd1cba70ee16a394eaacab5368f72818f9db))
* **WebAPI:** Reverted adding required to props as the PlexAPI is not accurate yet ([5f0991b](https://github.com/Reaparr/Reaparr/commit/5f0991b4c4d8433ea36f536d8bb09eb9b8f50148))
* **Web-UI:** Type error fix ([39b5878](https://github.com/Reaparr/Reaparr/commit/39b587802b625345d7624b18e4f06a3249cd35a0))


### Features

* **WebAPI:** Add disable background animation option in the Reaparr settings ([a7a42d9](https://github.com/Reaparr/Reaparr/commit/a7a42d9bb8bddbc975b8c706d77f723f1bcc3603))
* **Web-UI:** Added a connection status icon next to the server name on the downloads page ([6531dc3](https://github.com/Reaparr/Reaparr/commit/6531dc366f2ce6f485a130294c8382da58b16fa0))
* **Web-UI:** Added a edit icon to te editable folder path display name to make it clear this name can be changed ([5ac7508](https://github.com/Reaparr/Reaparr/commit/5ac7508198680f43454f826fdb8929dc59d6d7ac))
* **Web-UI:** Added a scratchpad page for testing components under the debug navigation menu ([b9d8877](https://github.com/Reaparr/Reaparr/commit/b9d8877eb92a9498ec6f7526687e33008b10d793))
* **Web-UI:** Added a select all button to the downloads table for every Plex server ([5fc8711](https://github.com/Reaparr/Reaparr/commit/5fc8711cf4bd2f1ebc94b1c99d4779ab10bb184c))
* **Web-UI:** Added a tooltip to the connection status of servers to indicate what it means ([f1c3189](https://github.com/Reaparr/Reaparr/commit/f1c31891ac2ba42aa06b523874989a9b7f78a463))
* **Web-UI:** Added an option to disable the animated background effect in the UI settings ([b74d3d8](https://github.com/Reaparr/Reaparr/commit/b74d3d88183cf22be44e4a1848fb0c460a70af3c))
* **Web-UI:** Added an toggle option to the app bar to disable the background ([085c241](https://github.com/Reaparr/Reaparr/commit/085c2419dc541ae3592787d9d1473a404452f636))
* **Web-UI:** Added debug options to mask server and library names, useful when taking screenshots ([0e424b0](https://github.com/Reaparr/Reaparr/commit/0e424b076552c0f4b6a5c91156b40dffc5788c96))
* **WebAPI:** Added flag whether a drive/directory has read or write permission when using the directory browser ([e3f0c8e](https://github.com/Reaparr/Reaparr/commit/e3f0c8eaaa45c2538bf93a15d4daa1604e359645))
* **Cypress:** Added way to generate DownloadTaskDTO test data for Cypress E2E tests ([204a4dc](https://github.com/Reaparr/Reaparr/commit/204a4dc3c4b1e63d355323b9bf2e9bd2acc64835))
* **WebAPI:** Allow server alias to be stored in the user settings and clean-up unused methods ([f4c0ffe](https://github.com/Reaparr/Reaparr/commit/f4c0ffee380628827f65686d3a95dac437d8a2e8))
* **Web-UI:** Allowed the server name to be editable in the server dialog ([344660c](https://github.com/Reaparr/Reaparr/commit/344660cacd57d613d1e8d76b52ca740a1fd153ce))
* **Web-UI:** Created a new user interface for the Downloads page which should be more performant ([64da99f](https://github.com/Reaparr/Reaparr/commit/64da99fa470f5ae6449e1b50c9d99797dc8b5d06))
* **Web-UI:** Display when a directory is not readable of writable in the DirectoryBrowser ([7d845d3](https://github.com/Reaparr/Reaparr/commit/7d845d34bcad8c5f6d121e00a3d1c532aae92354))
* **Web-UI:** Increases font size and color of every tooltip to increase readability ([3415568](https://github.com/Reaparr/Reaparr/commit/34155681bf385bf5092e51d50754de63e8d3e2ab))
* **WebAPI:** Migrating the startup process to the new webapplicationbuilder ([b7acf96](https://github.com/Reaparr/Reaparr/commit/b7acf964b8e72ac405a84e58ea77034ce1a6e2f7))
* **WebAPI:** Setup FastEndpoints and added test endpoint ([8a3d1d5](https://github.com/Reaparr/Reaparr/commit/8a3d1d593df32ef23b2e4defbc9667ddb381000d))
* **WebAPI:** The FolderPaths can now be changed for DownloadTasks that have not yet been started ([8c7bc13](https://github.com/Reaparr/Reaparr/commit/8c7bc13dea7e48baeb7a41741a8835a848bb99a1))
* **Web-UI:** The Print debug component now has an always expanded option ([fc41634](https://github.com/Reaparr/Reaparr/commit/fc416349d5b0018f0ecc0233bbfbd669b6024dd8))
* **Web-UI:** Toggeling the expansion of the download rows in the download table can now be done by clicking the row ([d058b59](https://github.com/Reaparr/Reaparr/commit/d058b59a05e7dac2e75ca2af75657ffb878c439b))


### Performance Improvements

* **Web-UI:** Added no transition option to improve performance for the QTreeViewTable ([ae32949](https://github.com/Reaparr/Reaparr/commit/ae32949cb52628a1752f4d505b9dc44c80bb2028))
* **Web-UI:** Enabled pagination for the Downloads which should significantly improve performance when downloading a huge number of media ([5ccde7c](https://github.com/Reaparr/Reaparr/commit/5ccde7c0a5e4e10652675668ac6fc2504265a546))
* **Web-UI:** Reaparr should load faster now by preloading the background on initial page load ([1d57be0](https://github.com/Reaparr/Reaparr/commit/1d57be062e884614d4853565528935e4c429c284))


### Reverts

* **Web-UI:** Revert mainAPI.ts ([3414be6](https://github.com/Reaparr/Reaparr/commit/3414be61833f5bafb6be81facde9897740b28be4))
* **WebAPI:** Revert OpenAPIPlex integration ([e50993a](https://github.com/Reaparr/Reaparr/commit/e50993ae2ef98556c82464fe0a72784a6fd4be31))

# [0.14.0](https://github.com/Reaparr/Reaparr/compare/v0.13.0...v0.14.0) (2023-06-22)


### Bug Fixes

* **Translations:** Added translations for the media selection dialog ([8f0c808](https://github.com/Reaparr/Reaparr/commit/8f0c8080038669365c3753ab384000687adbb6a6))
* **Translations:** Added translations for the Plex Account selector in the top right corner ([3aca494](https://github.com/Reaparr/Reaparr/commit/3aca49467c527df938ee8b9a627e944d59e9a151))
* **Web-UI:** Ensured the media selection range cannot exceed the other value, prevents min > max and max < min ([0776baf](https://github.com/Reaparr/Reaparr/commit/0776bafe00c049f761d9cdf80405f226073b98b0))
* **Web-UI:** Fixed empty help dialog appearing for options that have no text available ([8aeb3ef](https://github.com/Reaparr/Reaparr/commit/8aeb3efff460867b2b8035d261ed6db4fcb6821b))
* **Web-UI:** Fixed missing translations for the account selector in the top right corner ([943f12f](https://github.com/Reaparr/Reaparr/commit/943f12ff6444c7024302dbff5af6a10c9e3f61e1))
* **Web-UI:** Fixed the download commands not working when download confirmations have been disabled ([8cbd736](https://github.com/Reaparr/Reaparr/commit/8cbd736253358b4b29a9f3cf009d9ab8caf6543e))
* **Web-UI:** Fixed the DownloadSpeedLimit not displaying the correct value when changing in the server dialog ([e4a059f](https://github.com/Reaparr/Reaparr/commit/e4a059f02a40ede3ed42fc5f58763e67398fa080))
* **Web-UI:** Fixed the index shown in the MediaTable not being the same as the one coming from the back-end ([2100fef](https://github.com/Reaparr/Reaparr/commit/2100fef77d605d002c59dc7f69c9d4404a6eacff))
* **WebAPI:** Fixed the media data not being properly sorted, this will now use Natural sort by using the title instead of the sortTitle ([603d1fe](https://github.com/Reaparr/Reaparr/commit/603d1fe209283ab27161c56cbcb30432caecb602))
* **Web-UI:** Fixed the media table sort requiring two clicks to begin sorting ([e024617](https://github.com/Reaparr/Reaparr/commit/e024617babb4c47f3cee625fe082e2622365c05c))
* **Web-UI:** Fixed the MediaTable sorting not correctly using the same sorting as the back-end ([27613f1](https://github.com/Reaparr/Reaparr/commit/27613f1fdc055b744595843767aa791ae5806eaa))
* **WebAPI:** Fixed the PlexServerConnections connection status not being retrieved when requesting the PlexServers ([53b236e](https://github.com/Reaparr/Reaparr/commit/53b236ecd6b6f97634bc352ca2151d71b7b7f46d))
* **Web-UI:** Fixed the PlexStatus icon displayed next to the server names not being updated when it changes ([29b4b49](https://github.com/Reaparr/Reaparr/commit/29b4b49f75725937a7a4f268f4f1153457eb2afa))
* **Web-UI:** Fixed the Poster / Table dropdown selector not working due to Pinia migration ([c308986](https://github.com/Reaparr/Reaparr/commit/c308986e629493ccf0c2c7b8c84d84ea747eea1d))
* **Web-UI:** Fixed the service layer initializing too early when for example Pinia is not ready yet, this is now dependent on a Nuxt hook ([289de1d](https://github.com/Reaparr/Reaparr/commit/289de1de57c92c48efb4eee1c385aca191c41d68))
* **Web-UI:** Fixed the settings being updated on page load when nothing could have changed ([7c44fd5](https://github.com/Reaparr/Reaparr/commit/7c44fd5d9d3b0abc68751de6877bf9b59cb30df6))


### Features

* **Web-UI:** Added a selection button to the MediaTable to make it way easier to make media selections ([0323cbf](https://github.com/Reaparr/Reaparr/commit/0323cbf289f91277bc77fcd55f147bf845aa35a2))


### Performance Improvements

* **Web-UI:** Replaced the settings system with Pinia instead of an observable store, this should improve performance ([a628731](https://github.com/Reaparr/Reaparr/commit/a62873196bd51b019ef2ee3310c02ec0f699b30c))
* **Web-UI:** Settings are now updated once every second when something changes, this debounce effect prevents DDOS'ing the back-end ([a8116d3](https://github.com/Reaparr/Reaparr/commit/a8116d3ee533c41167c55f53efe298ca78965d32))

# [0.14.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.13.0...v0.14.0-dev.1) (2023-06-22)


### Bug Fixes

* **Translations:** Added translations for the media selection dialog ([8f0c808](https://github.com/Reaparr/Reaparr/commit/8f0c8080038669365c3753ab384000687adbb6a6))
* **Translations:** Added translations for the Plex Account selector in the top right corner ([3aca494](https://github.com/Reaparr/Reaparr/commit/3aca49467c527df938ee8b9a627e944d59e9a151))
* **Web-UI:** Ensured the media selection range cannot exceed the other value, prevents min > max and max < min ([0776baf](https://github.com/Reaparr/Reaparr/commit/0776bafe00c049f761d9cdf80405f226073b98b0))
* **Web-UI:** Fixed empty help dialog appearing for options that have no text available ([8aeb3ef](https://github.com/Reaparr/Reaparr/commit/8aeb3efff460867b2b8035d261ed6db4fcb6821b))
* **Web-UI:** Fixed missing translations for the account selector in the top right corner ([943f12f](https://github.com/Reaparr/Reaparr/commit/943f12ff6444c7024302dbff5af6a10c9e3f61e1))
* **Web-UI:** Fixed the download commands not working when download confirmations have been disabled ([8cbd736](https://github.com/Reaparr/Reaparr/commit/8cbd736253358b4b29a9f3cf009d9ab8caf6543e))
* **Web-UI:** Fixed the DownloadSpeedLimit not displaying the correct value when changing in the server dialog ([e4a059f](https://github.com/Reaparr/Reaparr/commit/e4a059f02a40ede3ed42fc5f58763e67398fa080))
* **Web-UI:** Fixed the index shown in the MediaTable not being the same as the one coming from the back-end ([2100fef](https://github.com/Reaparr/Reaparr/commit/2100fef77d605d002c59dc7f69c9d4404a6eacff))
* **WebAPI:** Fixed the media data not being properly sorted, this will now use Natural sort by using the title instead of the sortTitle ([603d1fe](https://github.com/Reaparr/Reaparr/commit/603d1fe209283ab27161c56cbcb30432caecb602))
* **Web-UI:** Fixed the media table sort requiring two clicks to begin sorting ([e024617](https://github.com/Reaparr/Reaparr/commit/e024617babb4c47f3cee625fe082e2622365c05c))
* **Web-UI:** Fixed the MediaTable sorting not correctly using the same sorting as the back-end ([27613f1](https://github.com/Reaparr/Reaparr/commit/27613f1fdc055b744595843767aa791ae5806eaa))
* **WebAPI:** Fixed the PlexServerConnections connection status not being retrieved when requesting the PlexServers ([53b236e](https://github.com/Reaparr/Reaparr/commit/53b236ecd6b6f97634bc352ca2151d71b7b7f46d))
* **Web-UI:** Fixed the PlexStatus icon displayed next to the server names not being updated when it changes ([29b4b49](https://github.com/Reaparr/Reaparr/commit/29b4b49f75725937a7a4f268f4f1153457eb2afa))
* **Web-UI:** Fixed the Poster / Table dropdown selector not working due to Pinia migration ([c308986](https://github.com/Reaparr/Reaparr/commit/c308986e629493ccf0c2c7b8c84d84ea747eea1d))
* **Web-UI:** Fixed the service layer initializing too early when for example Pinia is not ready yet, this is now dependent on a Nuxt hook ([289de1d](https://github.com/Reaparr/Reaparr/commit/289de1de57c92c48efb4eee1c385aca191c41d68))
* **Web-UI:** Fixed the settings being updated on page load when nothing could have changed ([7c44fd5](https://github.com/Reaparr/Reaparr/commit/7c44fd5d9d3b0abc68751de6877bf9b59cb30df6))


### Features

* **Web-UI:** Added a selection button to the MediaTable to make it way easier to make media selections ([0323cbf](https://github.com/Reaparr/Reaparr/commit/0323cbf289f91277bc77fcd55f147bf845aa35a2))


### Performance Improvements

* **Web-UI:** Replaced the settings system with Pinia instead of an observable store, this should improve performance ([a628731](https://github.com/Reaparr/Reaparr/commit/a62873196bd51b019ef2ee3310c02ec0f699b30c))
* **Web-UI:** Settings are now updated once every second when something changes, this debounce effect prevents DDOS'ing the back-end ([a8116d3](https://github.com/Reaparr/Reaparr/commit/a8116d3ee533c41167c55f53efe298ca78965d32))

# [0.13.0](https://github.com/Reaparr/Reaparr/compare/v0.12.0...v0.13.0) (2023-06-13)


### Bug Fixes

* **WebAPI:** Fixed Plex server HTTPS connections not working due to missing user-agent ([8f9a48a](https://github.com/Reaparr/Reaparr/commit/8f9a48a1376a09e2ba897cc4847d85e900bfe3af))
* **GithubActions:** Fixed the caching of back-end nuget packages by specificing the package.lock.json path ([d5e67b3](https://github.com/Reaparr/Reaparr/commit/d5e67b3d91a8fc4af173dfc23bc3b91d8e932373))
* **WebAPI:** Fixed the CreatedAt and LastSeen values being incorrect when displaying the Server Dialog ([4c0bd15](https://github.com/Reaparr/Reaparr/commit/4c0bd159a608815d3f39bce05bcaaa3224a3d07a))
* **WebAPI:** Fixed the download confirmation dialog displaying a checkbox which is not needed ([8c894cb](https://github.com/Reaparr/Reaparr/commit/8c894cb9cb9a0da869e529b73303d7360c889ce2))
* **WebAPI:** Fixed the downloading failing when connecting with an HTTPS connection ([2ed6c48](https://github.com/Reaparr/Reaparr/commit/2ed6c48b817d68d61d3601265144a56b0e14a586))
* **Web-UI:** Fixed the empty Server Dialog -> Download Destinations page when no libraries are available by displaying an error text ([c527d6b](https://github.com/Reaparr/Reaparr/commit/c527d6bc5d8fee9987f19fda1b6adc7ae7d5afa9))
* **WebAPI:** Fixed the logging being formatted in a bloated redundant way, it should now be more compact ([9bc1b8d](https://github.com/Reaparr/Reaparr/commit/9bc1b8d651337f70addbd57a1625cf04d323779e))
* **WebAPI:** Fixed the UrlMaskingOperator being matched on everything ([e5a5579](https://github.com/Reaparr/Reaparr/commit/e5a5579b3b44af213045954000b6a28ea5194b32))
* **Web-UI:** Fixed the width being too large of the download details dialog ([3d87b7a](https://github.com/Reaparr/Reaparr/commit/3d87b7a7d8c8d7ff4d51b5742e5d30549ff8db01))
* **GithubActions:** Specified the solution to build ([0f62a44](https://github.com/Reaparr/Reaparr/commit/0f62a44ccd9ef4a53ff7a205e9a1b84c5ffb839f))
* **GithubActions:** Specified the solution to restore ([43a188b](https://github.com/Reaparr/Reaparr/commit/43a188b9f4b1584eea62a0a228e6aa95603ae2b1))


### Features

* **WebAPI:** All sensitive data that is logged is now masked, which should make sharing the logs much safer. ([de96ee3](https://github.com/Reaparr/Reaparr/commit/de96ee3d7036325e5c15085d98b29cc2d3e57dec))
* **Web-UI:** Improved the layout of the server data displayed in the Server settings dialog ([b456ed0](https://github.com/Reaparr/Reaparr/commit/b456ed06cf530de69fc19d1a3e85de25a4478806))


### Performance Improvements

* **Docker:** Added --no-restore to the build step and used --locked-mode to force the use of the NuGet package.lock.json ([fb1a63f](https://github.com/Reaparr/Reaparr/commit/fb1a63f80754a0665302f949936e4e0aa0269a4c))
* **GithubActions:** Possible optimization to share the build step for the back-end testing jobs ([6e38832](https://github.com/Reaparr/Reaparr/commit/6e38832a228e4516808a16082cb55fc0e5354e94))


### Reverts

* **GithubActions:** Revert attempt to split the build step for back-end testing ([77e4ec8](https://github.com/Reaparr/Reaparr/commit/77e4ec874e1745aa49adf1c8c303ba703acb97b4))

# [0.13.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.12.0...v0.13.0-dev.1) (2023-06-13)


### Bug Fixes

* **WebAPI:** Fixed Plex server HTTPS connections not working due to missing user-agent ([8f9a48a](https://github.com/Reaparr/Reaparr/commit/8f9a48a1376a09e2ba897cc4847d85e900bfe3af))
* **GithubActions:** Fixed the caching of back-end nuget packages by specificing the package.lock.json path ([d5e67b3](https://github.com/Reaparr/Reaparr/commit/d5e67b3d91a8fc4af173dfc23bc3b91d8e932373))
* **WebAPI:** Fixed the CreatedAt and LastSeen values being incorrect when displaying the Server Dialog ([4c0bd15](https://github.com/Reaparr/Reaparr/commit/4c0bd159a608815d3f39bce05bcaaa3224a3d07a))
* **WebAPI:** Fixed the download confirmation dialog displaying a checkbox which is not needed ([8c894cb](https://github.com/Reaparr/Reaparr/commit/8c894cb9cb9a0da869e529b73303d7360c889ce2))
* **WebAPI:** Fixed the downloading failing when connecting with an HTTPS connection ([2ed6c48](https://github.com/Reaparr/Reaparr/commit/2ed6c48b817d68d61d3601265144a56b0e14a586))
* **Web-UI:** Fixed the empty Server Dialog -> Download Destinations page when no libraries are available by displaying an error text ([c527d6b](https://github.com/Reaparr/Reaparr/commit/c527d6bc5d8fee9987f19fda1b6adc7ae7d5afa9))
* **WebAPI:** Fixed the logging being formatted in a bloated redundant way, it should now be more compact ([9bc1b8d](https://github.com/Reaparr/Reaparr/commit/9bc1b8d651337f70addbd57a1625cf04d323779e))
* **WebAPI:** Fixed the UrlMaskingOperator being matched on everything ([e5a5579](https://github.com/Reaparr/Reaparr/commit/e5a5579b3b44af213045954000b6a28ea5194b32))
* **Web-UI:** Fixed the width being too large of the download details dialog ([3d87b7a](https://github.com/Reaparr/Reaparr/commit/3d87b7a7d8c8d7ff4d51b5742e5d30549ff8db01))
* **GithubActions:** Specified the solution to build ([0f62a44](https://github.com/Reaparr/Reaparr/commit/0f62a44ccd9ef4a53ff7a205e9a1b84c5ffb839f))
* **GithubActions:** Specified the solution to restore ([43a188b](https://github.com/Reaparr/Reaparr/commit/43a188b9f4b1584eea62a0a228e6aa95603ae2b1))


### Features

* **WebAPI:** All sensitive data that is logged is now masked, which should make sharing the logs much safer. ([de96ee3](https://github.com/Reaparr/Reaparr/commit/de96ee3d7036325e5c15085d98b29cc2d3e57dec))
* **Web-UI:** Improved the layout of the server data displayed in the Server settings dialog ([b456ed0](https://github.com/Reaparr/Reaparr/commit/b456ed06cf530de69fc19d1a3e85de25a4478806))


### Performance Improvements

* **Docker:** Added --no-restore to the build step and used --locked-mode to force the use of the NuGet package.lock.json ([fb1a63f](https://github.com/Reaparr/Reaparr/commit/fb1a63f80754a0665302f949936e4e0aa0269a4c))
* **GithubActions:** Possible optimization to share the build step for the back-end testing jobs ([6e38832](https://github.com/Reaparr/Reaparr/commit/6e38832a228e4516808a16082cb55fc0e5354e94))


### Reverts

* **GithubActions:** Revert attempt to split the build step for back-end testing ([77e4ec8](https://github.com/Reaparr/Reaparr/commit/77e4ec874e1745aa49adf1c8c303ba703acb97b4))

# [0.12.0](https://github.com/Reaparr/Reaparr/compare/v0.11.1...v0.12.0) (2023-05-29)


### Bug Fixes

* **Database:** Fixed a null exception when a library with no media is returned ([970473e](https://github.com/Reaparr/Reaparr/commit/970473e490687c4cc7b9b3fb35716fb63d8b3e8f))
* **Web-UI:** Fixed the single column media posters jumping to the correct size when navigating libraries ([9c6cad9](https://github.com/Reaparr/Reaparr/commit/9c6cad9fb0a14328e7d5e0bd128849110624b57d))
* **Web-UI:** Fixed the verification dialog not appearing when 2FA is enabled ([8150978](https://github.com/Reaparr/Reaparr/commit/815097817684ab7141b8657ce85d9c03331d15b6))


### Features

* **Web-UI:** A home icon is displayed next to the server list when that server is owned by a Plex account ([fe8ed71](https://github.com/Reaparr/Reaparr/commit/fe8ed71bcdab45f26323973fd33b37c49ea76726))
* **Web-UI:** The Plex servers on the left side are now ordered from owned to then sorted by name ([dec9bb0](https://github.com/Reaparr/Reaparr/commit/dec9bb0646e3ded70c03b6f96e1d2a2b95f8f005))

# [0.12.0-dev.1](https://github.com/Reaparr/Reaparr/compare/v0.11.1...v0.12.0-dev.1) (2023-05-29)


### Bug Fixes

* **Database:** Fixed a null exception when a library with no media is returned ([970473e](https://github.com/Reaparr/Reaparr/commit/970473e490687c4cc7b9b3fb35716fb63d8b3e8f))
* **Web-UI:** Fixed the single column media posters jumping to the correct size when navigating libraries ([9c6cad9](https://github.com/Reaparr/Reaparr/commit/9c6cad9fb0a14328e7d5e0bd128849110624b57d))
* **Web-UI:** Fixed the verification dialog not appearing when 2FA is enabled ([8150978](https://github.com/Reaparr/Reaparr/commit/815097817684ab7141b8657ce85d9c03331d15b6))


### Features

* **Web-UI:** A home icon is displayed next to the server list when that server is owned by a Plex account ([fe8ed71](https://github.com/Reaparr/Reaparr/commit/fe8ed71bcdab45f26323973fd33b37c49ea76726))
* **Web-UI:** The Plex servers on the left side are now ordered from owned to then sorted by name ([dec9bb0](https://github.com/Reaparr/Reaparr/commit/dec9bb0646e3ded70c03b6f96e1d2a2b95f8f005))

## [0.11.1](https://github.com/Reaparr/Reaparr/compare/v0.11.0...v0.11.1) (2023-05-28)


### Bug Fixes

* **Web-UI:** Fixed the boot loop logo due to wrong url used when opening the web ui ([768e08b](https://github.com/Reaparr/Reaparr/commit/768e08bab1867c1b8b514e9dfd0242852c32b533))

# [0.11.0](https://github.com/Reaparr/Reaparr/compare/v0.10.0...v0.11.0) (2023-05-27)


### Bug Fixes

* **Web-UI:** Cleaned up and fixed the 2FA process of creating a PlexAccount ([0332b8e](https://github.com/Reaparr/Reaparr/commit/0332b8e92b6239eabbd6d60095330a65c4f2f011))
* **Web-UI:** CSS .glass-background now changes color based on dark/light mode ([29f0c1f](https://github.com/Reaparr/Reaparr/commit/29f0c1f563e3ac6e6c98c4dd449855697c89efc7))
* **Web-UI:** Display the default image when failing to request a thumbnail in the PosterView of media ([5edad67](https://github.com/Reaparr/Reaparr/commit/5edad67a3bcd96c04201b31d9f1e34f4e10a74da))
* **Web-UI:** Ensured the plugins are only running on client when SSR: true ([23939a6](https://github.com/Reaparr/Reaparr/commit/23939a693d54bf0b926168b98258b1371b226ff6))
* **Web-UI:** Fixed alignment of the setup page tab contents ([ef51256](https://github.com/Reaparr/Reaparr/commit/ef51256f2bb109186c4ae2f43fa4f1bf7ef0e3f5))
* **Web-UI:** Fixed the AccountDialog not closing after an account has been deleted ([6411108](https://github.com/Reaparr/Reaparr/commit/6411108aa1434d04494f85ade68f5f0d2208d2de))
* **Web-UI:** Fixed the Alphabet navigation for the Poster view of the media collection ([13ca76c](https://github.com/Reaparr/Reaparr/commit/13ca76c72c633fe6d7b303479468c29d23112dec))
* **Web-UI:** Fixed the BaseButton not allowing the passing in of the default slot content ([4164634](https://github.com/Reaparr/Reaparr/commit/4164634f9184539d81387e181d0fc5bbf3c433db))
* **Web-UI:** Fixed the confirmation dialog not showing wen pressing the Reset Database button under settings => advanced ([1dcf2df](https://github.com/Reaparr/Reaparr/commit/1dcf2df66e766ede25ea52032d46de28fa2cd5fd))
* **Web-UI:** Fixed the connections not being displayed when checking the server connections ([232686a](https://github.com/Reaparr/Reaparr/commit/232686a572e3de7889789f0f5fa80a66cf6ab6b8))
* **Web-UI:** Fixed the DetailsOverview navigating and loading correctly ([9b6c13c](https://github.com/Reaparr/Reaparr/commit/9b6c13c25cf5494d2e5fe78f5d63bee3c1eedc65))
* **Web-UI:** Fixed the display of refreshing the library data ([1a4a56c](https://github.com/Reaparr/Reaparr/commit/1a4a56c8d9d676d846a474166276a986b70cdcbc))
* **Web-UI:** Fixed the download table action buttons wraping due to not enough space ([0f25689](https://github.com/Reaparr/Reaparr/commit/0f256896812de181f205087a277bf8159d9c2155))
* **Web-UI:** Fixed the highlight causing big margins around the elements that it's applies to ([af044a6](https://github.com/Reaparr/Reaparr/commit/af044a6344984a8592864257ed149bc4e823ad48))
* **Web-UI:** Fixed the hover and click not working on TVshow links to display the details page ([34eadc1](https://github.com/Reaparr/Reaparr/commit/34eadc13ec052a6c7f38d01b6f61a4f6acad922d))
* **Web-UI:** Fixed the inconsistent heights in relation to the content of the Dialogs based on QCardDialog ([95cc50b](https://github.com/Reaparr/Reaparr/commit/95cc50b9ee4e4a49f201b2665d16c8632567de23))
* **Web-UI:** Fixed the media details not displaying and the opening/closing of the DetailsOverview is now handled by eventbus. ([70a1535](https://github.com/Reaparr/Reaparr/commit/70a15359a050df61062ffc794eab2507367e4836))
* **Web-UI:** Fixed the MediaDetailsDialog css being applied to all dialog components ([9d565a9](https://github.com/Reaparr/Reaparr/commit/9d565a9930a5b62ce9ff3ce1d19d8dfdebdd5e68))
* **Web-UI:** Fixed the navigating between TvShow and TvShowDetail that it maintains the scroll of the MediaOverview ([afd8ebe](https://github.com/Reaparr/Reaparr/commit/afd8ebe9f932dcf757badd1ad6f5696c3e35d5b7))
* **Web-UI:** Fixed the Reaparr logo margin in the AppBar at the top ([ea117d7](https://github.com/Reaparr/Reaparr/commit/ea117d7e962d3ae81514a0edcefb7683d5a59e67))
* **Web-UI:** Fixed the poster media view not handling huge 50.000+ media libraries ([2603092](https://github.com/Reaparr/Reaparr/commit/2603092c6322f934e9a8f3233a3bceb2053f7bf0))
* **Web-UI:** Fixed the prop persistent not being passed into q-dialog in the QCardDialog ([0fac6b0](https://github.com/Reaparr/Reaparr/commit/0fac6b0d5cd8b4f9d260e97bbfe14e9514a206c6))
* **Web-UI:** Fixed the repeated Library refresh request issue ([2defbed](https://github.com/Reaparr/Reaparr/commit/2defbedfcb1fc9b4dee7581d3edb79413535e1ca))
* **Web-UI:** Fixed the selection of rows and passing through the download commands ([50561d1](https://github.com/Reaparr/Reaparr/commit/50561d12a5bcadd8b7b491969e89c9383b7b08bf))
* **Web-UI:** Fixed the wrong color value passed in GoToButton on the home page ([7f74ea4](https://github.com/Reaparr/Reaparr/commit/7f74ea48a26dbf43cf57423c17dc8fd827d78cfd))
* **Web-UI:** Hidden the Database section under settings as the "Reset Database" button is not working in the short term ([cb39d06](https://github.com/Reaparr/Reaparr/commit/cb39d061e6081fb14616725dd92886936ab8f968))
* **Web-UI:** Improved the vertical letter navigation on the media overview page to align and stretch properly while making it a bit bigger ([7d59121](https://github.com/Reaparr/Reaparr/commit/7d59121fc97fb5806b6518a84bff5b24efc2a51b))
* **Web-UI:** include input,select and textarea when determining the text-color ([74d1da9](https://github.com/Reaparr/Reaparr/commit/74d1da99ebd4e5b694f3ece21667e4e34fbe4da5))
* **Web-UI:** Mock data now respects the seed setting and will auto-increment when multiple elements are generated ([c6ed02a](https://github.com/Reaparr/Reaparr/commit/c6ed02a2f1ab16692d7a95a4309f5113e54b1cff))
* **Web-UI:** On completion of checking all server connections in the dialog, the treeview will now collapse ([de3681c](https://github.com/Reaparr/Reaparr/commit/de3681cb27159e0200674a47f28ac730ecc33631))
* **Web-UI:** Set a max-width for the confirmation dialog to not take up 100% screen width ([d354bb6](https://github.com/Reaparr/Reaparr/commit/d354bb60c5b74a9b5fcdcde195c427a54eab73e4))
* **WebAPI:** The media quality formats are now added to the PlexMediaSlim object ([3b15052](https://github.com/Reaparr/Reaparr/commit/3b15052837701da225beba35bf2880b2bd9a299a))


### Features

* **WebAPI:** Added a "debugMode" settings property that will show/hide debugging functionality ([5b90812](https://github.com/Reaparr/Reaparr/commit/5b908121abbc44cbae9fff276994232c8489309f))
* **Web-UI:** Added a highlight animation when navigating with the Alphabet navigation on the media page ([cb7a27d](https://github.com/Reaparr/Reaparr/commit/cb7a27d8afd169072f68347dee14abd1494b5908))
* **Web-UI:** Added a highlight around the poster when navigating with the Alphabet navigation in the poster media view ([a9b4def](https://github.com/Reaparr/Reaparr/commit/a9b4def5a0d54b618ff8067a97406e99e4442e4c))
* **WebAPI:** Added a separate endpoint for getting the full TvShow media data ([9e1d7f9](https://github.com/Reaparr/Reaparr/commit/9e1d7f94f50fbd0d99342238557d3f01a021326c))
* **Web-UI:** Added debug section under advanced settings which has a toggle to enable/disable debug mode ([0b65743](https://github.com/Reaparr/Reaparr/commit/0b65743407977f19e11d6227d789cf3a479fb40e))
* **Web-UI:** Added factory to generate mock Plex media data ([2035a4c](https://github.com/Reaparr/Reaparr/commit/2035a4c6f48fbe9924b50c6a766bdca17b5b0887))
* **WebAPI:** Added index to the PlexMediaSlimDTO ([f32f093](https://github.com/Reaparr/Reaparr/commit/f32f0936f68ce336cf0c13807ceda8d17db4d246))
* **WebAPI:** Enabled XML-documentation display in the Nswag/Swagger UI ([225c453](https://github.com/Reaparr/Reaparr/commit/225c4531ae78a439be05fc51e16da269e7613355))
* **Web-UI:** The debug menu items are now only displayed when debugMode is enabled ([a8e4349](https://github.com/Reaparr/Reaparr/commit/a8e4349dbe807bf8f81c96abd0084d681eaf69e0))
* **Web-UI:** The Print component will now only be displayed when debugMode is enabled ([23654c8](https://github.com/Reaparr/Reaparr/commit/23654c85bcd857bdf4534ece39c3ad9dd66df5d6))
* **Web-UI:** The table overview when viewing the media in a library now works with virtual scrolling, meaning it can view huge libraries with ease ([b9beea4](https://github.com/Reaparr/Reaparr/commit/b9beea49c99267dd2253bea466e8e018021ceaba))


### Performance Improvements

* **Web-UI:** Calculating which letters to display in the Alphabet Navigation is now 90% faster ([45f116e](https://github.com/Reaparr/Reaparr/commit/45f116e12537a790700a21025140fe6036e4d302))
* **WebAPI:** Removed the allMedia option from the api endpoint /PlexLibrary/{id} ([736112a](https://github.com/Reaparr/Reaparr/commit/736112a351c88bce1fd0f538c1e8ae5403f53c22))
* **WebAPI:** The PlexMediaSlim now contains the thumbnail image url, this greatly speeds up the loading of the thumbnail ([3637711](https://github.com/Reaparr/Reaparr/commit/3637711cffcdb5dfe03fb4bcbcfb7fd63d2fcaa1))
* **WebAPI:** The TvShowDetail API endpoint now returns onl the data that is needs to significiantly increase performance when viewing Seasons ([4f0966e](https://github.com/Reaparr/Reaparr/commit/4f0966ed00f4c746e141b0c682e0739c2b1bd6bb))

## [0.11.0]

**Major migration of the front-end from Vue 2 / Nuxt 2 and Vuetify v2 to Vue 3 / Nuxt 3 and Quasar v2. Basically a complete rewrite of the front-end.**

### Added
- Added sorting to the library media page with the ability to sort by title, date added, date updated, and size.

### Changed
 - Major front-end migration to Vue 3 / Nuxt 3 and Quasar v2
 - Added a selection count to the library media page and media detail page.
 - Viewing a huge library media collection should be much smoother due to paginated loading and virtual scrolling.
 - Re-designed the Reaparr setup wizard to flow better and be more intuitive.
 - The estimated time shown when downloading a media item is now shown in a shorter notation, 06:45:09.

### Optimizations
 - Optimized the media viewing to be more performant and use less memory.
 - Calculating the download preview, which is shown when a pop-up opens that asks if you're sure that you want to download the selected media, is now done in the background and not on the fly.
 -

### Fixed
 - Fixed the laggyness when scrolling on the media pages when selecting a plex library.
 - Fixed the checkbox selection not working in the media pages when selecting a plex library.
 - Fixed the seasons when viewing a tvShow not being sorted correctly.
 - Fixed the logging spam "Something failed but no errors were available in the result"
 - Fixed the DownloadDetail dialog not containing the DownloadUrl when a task can be downloaded.
 - Fixed the Downloads count that is displayed in the menu to the left displaying an incorrect number, this number is now based on the amount of downloadable media entries


## [0.10.0-RC1]

This is most, not all, of the many changes that have been made in this version.

### Added
 - Cypress Front-end testing

### Changed
 - Each PlexServer now has multiple connections available which can be chosen individually, this should solve proxy and connection issues with servers.
 - Each PlexServer can now have a preferred connection that can be set in the server settings.
 - Changed the infrastructure for the download and fileMerge process to be hosted in the Quartz Background services.
 - Big re-organization of the PlexAccount setup process.
 - Upgraded to .NET 7.0 and Entity Framework 7.0, as well as many other dependencies.

### Fixed
 - Fixed the two-factor authentication not working due to the Plex error not being passed on from the http client
 - Fixed the front-end page data not refreshing when deleting an PlexAccount
 - Fixed download process not working when the PlexServer is behind a proxy
 - Fixed the timeout issue when communicating with a big PlexServer, it's currently 60 seconds before it times out.
 - Fixed "cannot access the file" exceptions which were due to resources not being disposed correctly.

### Optimizations
 - Optimized the token retrieval process for Downloads, this should make downloads more resilient to token refreshes.
 - Optimized the download progress to the front-end, this should make the download progress more accurate and less laggy.
 - Optimized all the project to a vertical slice architecture, this should make the project more maintainable and easier to extend.
 - Optimized the logging to be more consistent and easier to read.

## [0.9.1]

### Added
 - Added a setup question on the home page instead of forcefully redirecting to the setup page when the setup hasn't been yet skipped or completed
### Changed
 - Made the updating of settings in the front-end a true observable to make it chain-able and await-able to only do stuff after it has updated the settings
### Fixed
 - Fixed the setup loop that happened for some users where they got redirected back to the setup screen after finishing or skipping by removing the redirect
 - Fixed the downloadSegments setting not updating correctly when changed

## [0.9.0]

This has been a major refactoring with many unit and integration tests added to ensure stability.
This means you will have to empty the config folder before installing to ensure proper workings.

Note: This, by a long shot, doesn't encompasses all the changes and fixes that have been made in this version due to the large scope of the changes.

### Added
 - Per server configurable download speed limit (See server settings > Server Configuration)
 - Per server and library configurable folder destination where media downloaded will automatically be moved too.
 - German UI language (Thanks to [Padso4tw](https://github.com/padso4tw)!)
 - Jest and Cypress testing infrastructure
 - Added a new server command in the server settings to inspect a server connection and attempt to fix it.
 - Added a loading screen with a rotating logo

### Changed
 - Removed batch commands from the download page, these were not working and overcomplicated things too much.
 - Migrated project to .NET 6, which brings many performance improvements
 - Added a loading icon to the button when checking the server status in the server configuration
 - The server command "Re-sync Library media" now displays a loading animation.
 - Replaced every button with a more performant and consistent button construction
 - Thumbnails displayed for movies and tvShows on the library pages in poster mode are now displayed from cache when navigating around Reaparr.
 - Rewrote the code for the entire download process to be more stable and allow for future features
 - Rewrote the user settings modules (ReaparrConfig.json) which is now easy to extend and more resilient.
 - Many performance improvements!

### Fixed
 - Fixed the setup of Plex accounts in Reaparr which was failing due to a login format change on the side of Plex
 - Fixed the slow downloads by increasing the download buffer, might make it configurable based on the hardware Reaparr is run on. (Thanks to [BakasuraRCE](https://github.com/BakasuraRCE)!)
 - Fixed the opening of the server settings not defaulting back to its first tab
 - Fixed the download progress not updating after a while due to SignalR disconnects
 - Fixed the retrieval of the ServerStatus not working when a timeout happens.
 - Fixed the notifications not always being shown and updated correctly when an error happens.
 - Fixed the download confirmation window not hiding after clicking confirm #122
 - Fixed the page background effect breaking when the browser does not support WebGL. It will now display a still image of the background.

## [0.8.7]

### Added

- Added two-factor authentication compatibility, meaning Reaparr now works with two-factor authentication protected Plex accounts.
- Added the awesome French translation from @starnakin, thank you so much!
- Added a progress window showing the individual servers being connected to when setting up an PlexAccount.
- Added a warning that deleting an plexAccount might take a long time due to the amount of data which has to be deleted.
- Added a thank you for the awesome contribution from Starnakin to the README.
- Added migration check for adding ClientId to already created Plex accounts, this avoids users having to re-setup their accounts in Reaparr.

### Changed

- When confirming an action in the confirmation dialog, a loading spinner will now show.
- When a translation is missing, it will now show the English variant.
- When no downloads have been selected in the download page, the "Clear Completed" is now disabled.
- Updated to the new PlexAPI SignIn process
- Improved the PlexApi HttpClient to return errors given by Plex.

### Fixed

- Fixed the "New device connected" spam that Plex server owners would get due to a randomly generated ClientId's being used per request by Reaparr. This is now unique and consistent for every PlexAccount.
- Fixed the delete button missing from the Plex account update window.
- Fixed the confirmation window prevented from being closed.
- Fixed the menu titles now being translatable.
- Fixed the DateTime settings not being translatable.
- Fixed the browser client not updating its store after resetting the database.
- Fixed the error window having a very wide window due to unwrapped text.
- Fixed the TvShows libraries getting stuck in a infinite loading loop when viewed, TV show libraries can now be viewed again.

## [0.8.6]

### Added

- Added an improved Notification sidebar
- Added all text as translations keys to the language file to ensure everything can get translated.
- Added Language switcher under Settings => UI, only supported English and the to be translated French.

### Changed

- Notifications can now be cleared with a click of a button
- Fixed the lang folder link in the README
- Added the French language file and language support (Still needs translations).
- Added the language option to the config file
- Rewritten how settings are saved, they should now work much better
- Added feedback section to the ReadMe
- Ensured the config/settings file is now better protected against corruption and invalid values

### Fixed

- Fixed the Letter navigation in Poster view not scrolling the page.
- Fixed the setup page not shown automatically on a new install.
- Fixed the percentage in download speed having too many decimals, namely in the Downloads page.
- Fixed where empty help buttons would show up next to options.
- Fixed the checkboxes in settings not working.
- Fixed the misalignment of the checkboxes in the settings page.
- Fixed an issue where statically generating the WebUI in development would return the wrong api url.
- Fixed an error when trying to add a Movie or TvShow destination folder under Settings => Paths, should now work correctly
- Fixed the "no downloads" message not always showing correctly when there are no downloads in progress.
- Fixed the setup page not showing the correct background and throwing an error when that happens
- Fixed the skip button during the setup wizard not appearing
