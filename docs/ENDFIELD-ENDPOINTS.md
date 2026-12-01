# Endpoints and schemas

Everything here is public and unauthenticated. The tool sends a fixed User-Agent
(`AnimeStudio-Packages/1.0 (+public package listing tool)`), no cookies and no
account or device identifiers. Values marked "observed" were seen in live responses
on 2026-12-01.

## How the parameters were found

- The installed GRYPHLINK 1.6.0 launcher binaries (read only, never run) contain the base
  host `launcher.gryphline.com`, the CN branding `hypergryph`, the routes
  `/api/game/get_latest`, `/api/launcher/get_latest`, `/api/proxy/batch_proxy`,
  `/api/launcher/config/main_page/get`, `/api/launcher/config/protocol/get`, and
  the parameter names `appcode`, `launcher_appcode`, `channel`, `sub_channel`,
  `launcher_sub_channel`, `target_app`, `game_files`, `patch.json`. Its local
  config (`Cache/Config/Config`) and the game's `config.ini` are encrypted.
- The values (`appcode` per region, launcher `appcode` per store, channel and
  sub-channel numbers) come from public community work: the Lutris installer for
  the launcher (Global launcher appcode) and the public API response archive
  `daydreamer-json/ak-endfield-api-archive` (all appcodes, channel numbers,
  manifest cipher constants). Only facts were taken from it; no code.
- The Global game appcode is also the first folder of every Global CDN path, which
  the local backend's release record already pinned.
- Every value was then confirmed against the live API.

## Channels

| key | API host | game appcode | launcher appcode | channel | sub_channel |
| --- | --- | --- | --- | --- | --- |
| global | launcher.gryphline.com | YDUTE5gscDZ229CW | TiaytKBUIEdoEwRT | 6 | 6 |
| global-epic | launcher.gryphline.com | YDUTE5gscDZ229CW | BBWoqCzuZ2bZ1Dro | 6 | 801 |
| global-gpg | launcher.gryphline.com | YDUTE5gscDZ229CW | TiaytKBUIEdoEwRT | 6 | 802 |
| cn | launcher.hypergryph.com | 6LL0KJuqHBVz33WK | abYeZZ16BPluCFyT | 1 | 1 |
| cn-bilibili | launcher.hypergryph.com | 6LL0KJuqHBVz33WK | abYeZZ16BPluCFyT | 2 | 2 |

`launcher_sub_channel` equals `sub_channel`.

## GET /api/game/get_latest

Query: `appcode`, `launcher_appcode`, `channel`, `sub_channel`,
`launcher_sub_channel`, optional `version` (the installed version; when it is an
older served version the response adds a patch).

```
action            int      1 observed
version           string   latest version, e.g. 1.7.2
request_version   string   echo of ?version
pkg               object   full package
  packs[]           {url, md5, package_size}   split zip volumes .zip.001..N (1 GiB each)
  total_size        int      installed bytes
  file_path         string   base of the loose file tree; {file_path}/game_files is the file manifest
  url, md5, package_size, file_id   single-archive fields (empty for split packages)
  sub_channel       string
  game_files_md5    string   MD5 of the encrypted game_files
  new_game_files_md5, package_type ("ALL_PACKAGE")
other_pkgs[]      (empty)
patch             object or null
  url               host only for v2 patches
  package_size, total_size, file_id, md5
  patches[]         {url, md5, package_size}   split zip volumes of the patch
  v2_patch_info_url / _size / _md5             plain JSON list of patched files (patch.json)
  v2_verify_files_url / _size / _md5           AES-encrypted {category: [{path, md5, size}]}
  v2_verify_category_list                      e.g. ["move", "patch"]
  cd_key            string   archive key returned with the patch
pre_patch         object or null
state, launcher_action, client_version, package_splitting, local_version_tip
```

Global volume URLs are unsigned; China volume URLs carry a signed, expiring
`auth_key` query and only work while fresh.

### game_files (`{file_path}/game_files`)

AES-256-CBC, PKCS7, then UTF-8 JSON lines: `{"path","md5","size"}`, one per
installed file (1673 files for 1.7.2). The CDN serves every listed file at
`{file_path}/{path}` with byte ranges and `ETag` = MD5, so single files can be
downloaded without the 1 GiB volumes. The launcher's own folder layout is used
(`Endfield_Data/StreamingAssets/VFS/...` etc.).

### patch.json (v2 patches)

```
{version, vfs_base_path, schema_version,
 files: [{name, name_path, md5, size, diffType,
          local_path?            new file inside the patch archive
          patch?: [{base_file, base_md5, base_size, patch, patch_size}]  HDiffPatch diff}]}
```

The patch archive volumes must be fetched as a whole; `patch.json` lists their
content but the diffs are not served loose.

## GET /api/game/get_latest_resources

Query: `appcode`, `game_version` (major.minor), `version`, `platform`
(`Windows`, `Android`, `iOS`, `PlayStation`), `rand_str` (the suffix of the
package folder in `file_path`, e.g. `1.7.2_<rand_str>`).

```
{resources: [{name: "main"|"initial", version, path}],
 configs (JSON string), res_version, patch_index_path, domain, resource_keys[]}
```

- `{path}/index_{name}.json`: Base64, then each byte minus a repeating ASCII key,
  then JSON `{isInitial, files: [{index, name, hash, size, type, md5, urlPath, manifest}], types, version, rebootVersion}`.
  Files are served at `{path}/{name}`.
- `{path}/patch.json`: plain JSON in the patch.json schema above; diffs are served
  at `{path}/Patch/{patch}`.

Older game versions are still answered (for example `version=1.6.4` with that package's
`rand_str` returned the final 1.6 resource release `11944529-13`, observed 2026-12-01), as is
`platform=Android` with the Windows package's `rand_str`. `missing-files` uses this to look up chunks
of an exact server, platform and version.

This is the same hot-update CDN the client uses after launch. The client's
`get_server_list` style config belongs to the game server login flow and is not
called.

## GET /api/launcher/get_latest and /api/launcher/get_latest_launcher

- `get_latest`: `appcode` (launcher), `channel`, `sub_channel`, `target_app`
  (`EndField`, `Official`, CN also `Arknights`) returns
  `{action, version, request_version, zip_package_url, md5, package_size, total_size, description}`.
- `get_latest_launcher`: `appcode`, `channel`, `sub_channel`, `ta` (lower case app)
  returns `{action, version, request_version, exe_url, exe_size}`.

Older launcher builds come from the community archive and are HEAD-checked.

## POST /api/proxy/web/batch_proxy and /api/proxy/batch_proxy

Body: `{"proxy_reqs":[{"kind": K, "<K>_req": {appcode, channel, sub_channel, language, platform}}]}`.
Kinds served on `web/batch_proxy`: `get_banner` (`banners[{url, md5, jump_url, ...}]`),
`get_announcement` (`tabs[{tabName, announcements[{content, jump_url, start_ts}]}]`),
`get_main_bg_image`, `get_sidebar`, `get_single_ent`. `batch_proxy` serves
`get_protocol` (`{dataVersion, protocol{version}}`). `/api/launcher/config/main_page/get`
answered `INVALID_PARAM` / `main page not exist` for every unauthenticated
combination tried and is not used.

Legal documents linked from the launcher binary:
`https://user.gryphline.com/{lang}/protocol/plain/{terms_of_service|privacy_policy|launcher/...}`
and `https://user.hypergryph.com/protocol/plain/...`.

## SKPORT web map (zonai.skport.com)

Anonymous GET routes used by the public map page (`game.skport.com/map/endfield`),
found in its JavaScript bundle:

| route | response `data` |
| --- | --- |
| `/web/v1/game/endfield/map/tree` | `maps[{id, name, levels[{id, name, regionSets, subLevels[{id, name, pos}]}]}]` |
| `/web/v1/game/endfield/map/catalog` | `mainTypes[{id, name, icon, subTypes[{id, name, pic, tagIds}]}]` |
| `/web/v1/game/endfield/map/bulletin` | `featureBulletin{id, title, content}` |
| `/web/v1/game/endfield/map/mark/list?mapId=&levelId=` | `marks[{id, templateId, levelId, pos{x,y,z}}], markTemplates[{id, name}]` |

Envelope: `{code, message, timestamp, data}`. Routes that need a signed-in user
(`map/me`, marking, routes, team, wiki item catalog which answers 401) are not called.

## Community archive and archive.org

- `raw.githubusercontent.com/daydreamer-json/ak-endfield-api-archive/archive/output/akEndfield/launcher/`
  `game/{6,801,802,1,2}/all.json` and `all_patch.json` (records `{updatedAt, req, rsp}`
  where `rsp` is a get_latest response), `game_resources/{6,1}/{platform}/all.json`,
  `launcher/{App}/{6,1}/all.json`, `launcherExe/{App}/{6,1}/all.json`.
- `web.archive.org/cdx/search/cdx?url=launcher.gryphline.com/api/game/get_latest*`
  (no snapshots of the API existed on 2026-12-01).

## Official news (web-news.gryphline.com)

Found in the official site's JavaScript (`endfield.gryphline.com`, CMS app code
`arknights_endfield_official`):

- `GET /api/bulletin?lang=&code=arknights_endfield_official&page=&pageSize=` (pageSize is capped at 20)
  returns `{code, msg, data: {list[{cid, tab ("notices"|"news"|...), sticky, title, author, displayTime (unix s), cover, extraCover, brief}], current, pageSize, total}}`.
- `GET /api/bulletin/{cid}?lang=&code=` returns the same fields plus `data` (article HTML).

The crawl saves both raw responses and `news/normalized/news-<lang>.json`
(`cid, tab, title, display_time_utc, url, date_ranges[], text`), where
`date_ranges` are the "YYYY/MM/DD HH:MM - YYYY/MM/DD HH:MM" periods found in the
text (event, banner, pass periods). The China site uses a different CMS host that
was not found in public code and is not crawled.

## VFS block categories

Resource index entries carry the game's VFS block `type`:

| type | category | | type | category |
| --- | --- | --- | --- | --- |
| 1 | initial-audio | | 13 | video |
| 2 | initial-bundle | | 14 | iv |
| 3 | initial-extend-data | | 15 | streaming |
| 4 | bundle-manifest | | 16 | dynamic-streaming |
| 5 | ifix-patch | | 17 | lua |
| 6-10 | audit-* | | 18 | table |
| 11 | bundle | | 19 | json-data |
| 12 | audio | | 20 | extend-data |
| 21 | hotfix-audio | | 22 | terrain |
| 101-104 | voice-chinese / english / japanese / korean | | 105-108 | lipsync-chinese / english / japanese / korean |

Type 23 (one 74-byte file) is not named. Each type is one block folder
(`VFS/<hash>/`); a voice or lip-sync pack is that block's `.blc` metadata plus its
`.chk` chunks. Mapping a pack to the logical files it fills in needs the `.blc`
reader that AnimeStudio already has. There are no separate high-resolution texture,
DLC or extra-resource packs in any response; `other_pkgs` is empty and `pre_patch`
was null on 2026-12-01 (the tool records it as a pre-download when served).

## archive.org captures of the CDNs

`web.archive.org/cdx/search/cdx?url=<host>/*&filter=statuscode:200&collapse=urlkey`
for `beyond.hg-cdn.com`, `beyond.hycdn.cn`, `launcher.hg-cdn.com`,
`launcher.hycdn.cn`, `launcher-rule.hg-cdn.com`. On 2026-12-01 this listed, among
others, the 8 volumes of the 0.5.27 Global closed beta (`uXUuLlNbIYmMMTlN/0.5/...
os_prod_cbt.zip.001-008`, about 15 GiB, captured January 2025), a CN 0.5.5 APK,
GRYPHLINK 1.0.0 and 1.0.2 installers, and 1.0 resource patch diffs. The beta
volumes now answer 403 on the CDN; the archive.org copies are the only public
source. No other beta build is reachable without tester credentials.

## Server data gaps covered

| source | what it gives | server gap |
| --- | --- | --- |
| skport-map `normalized/marks.json` | every public map mark with level, template, category and x/y/z | predefined building layouts (power pylons, relays, nexus), purification nodes, gates, teleports, chests, ores, plants, enemies and bosses, puzzles, collectibles |
| news `normalized/news-*.json` | article text, publish time and detected periods | activity and event periods, battle pass seasons, banner schedules, rate disclosures, patch notes per version |
| launcher-content | launcher banners and announcements with start times | notice schedule |
| resources (historical) | decoded indexes plus `table`, `json-data`, `ifix-patch`, `lua`, `hotfix-audio` files of every archived resource version, all platforms | table diffs across versions, served iFix and Lua hotfixes |
| SKPORT wiki | not public (401 without sign-in) | item drops, enemy drops, enhancement rules stay open |

## Clean-room statement

The packages feature set is inspired by MeiBrowser (a package browser for another publisher's games). MeiBrowser has no license, so none of its code, layout, icons or text was used or read beyond its README's feature list. Endpoint parameters and manifest formats come from the installed launcher's strings, live API responses and the public community documentation listed above.
