# Uploading Library of Ruina mods with SteamCMD

This is the recommended tooling to use over SteamworkUploader GUI, especially for agentic workflows.

## 1. One-time setup

```powershell
cd <your SteamCMD installation location>       # Alternatively add SteamCMD to your PATH
.\steamcmd.exe +login <steam_username> +quit   # first run updates SteamCMD itself, then asks for password + Steam Guard
```
The account has to own Library of Ruina. After a successful login, later runs reuse the cached login.

## 2. Write an item file (e.g. `mymod.vdf`)

```vdf
"workshopitem"
{
	"appid"            "1256670"
	"publishedfileid"  "0"
	"contentfolder"    "C:\\full\\path\\to\\my_mod\\upload"
	"previewfile"      "C:\\full\\path\\to\\my_mod\\upload\\preview.jpg"
	"visibility"       "0"
	"title"            "My Mod"
	"description"      "First line of the description.
Newlines inside the quotes are kept. [b]BBCode[/b] works."
	"changenote"       "Initial release"
}
```
- **New mod:** keep `"publishedfileid" "0"`.
- **Update an existing mod:** set it to the number after `?id=` in the item's Workshop URL
  (`https://steamcommunity.com/sharedfiles/filedetails/?id=1234567890` -> `"1234567890"`).
- **Update the files only:** leave out `title`, `description`, `previewfile` and `visibility`.
  Fields you leave out keep their current values, so only the files and the change note change.
- **VDF escaping:** write backslashes as `\\` and quotes as `\"`.

## 3. Upload

```powershell
.\steamcmd.exe +login <steam_username> +workshop_build_item "C:\full\path\to\mymod.vdf" +quit
```
A successful run ends with `Success.` and prints the published file ID. **For a new item, SteamCMD writes that ID
back into `publishedfileid` in the `.vdf`**, so reusing the same file later updates the item instead of creating a duplicate.

Then open the item at `https://steamcommunity.com/sharedfiles/filedetails/?id=<id>` to check it.

## Notes

- **Tags:** SteamCMD's item file has no tags field, so SteamCMD can't add the `Tag:` values from `desc.txt`.
  Tags you set once stay through later SteamCMD updates. To add tags, check the item's Workshop page for a tag editor.
  If it has none, do the first upload with SteamworkUploader (to set the tags) and use SteamCMD for every update after that.
- SteamworkUploader uploads the folder as-is, including `desc.txt` and `preview.jpg`. SteamCMD does the same.
  To keep those files out of the upload, point `contentfolder` at a clean copy of the mod.
- The preview image should be under 1 MB, or Steam rejects the upload.
- If an upload fails with a timeout or a generic failure, run it again; these errors are often temporary.
  If it fails with access denied, check that the item belongs to the account you logged in with.
