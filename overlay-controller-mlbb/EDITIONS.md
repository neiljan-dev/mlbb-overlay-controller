# Building and delivering the overlay editions

Run `./Publish-Editions.ps1` in PowerShell with the .NET 10 SDK. The script publishes two self-contained Windows x64 applications and prints the Admin executable and Client ZIP paths. Both machines need the Edge WebView2 Runtime for their embedded browser screens. In Visual Studio select the **Admin** or **Client** solution configuration. Debug and Release target the Admin edition.

## Author a pack

Launch **MLBB.Admin.exe** on the publisher account. The app opens directly to **Design x Animation** and uses the existing `%APPDATA%\MlbbOverlay` library. Create or edit overlays, save them, and use **Export pack** to sign the designs and their referenced overlay media. Legacy ZIP-format packs can be imported here and re-exported. Hero artwork referenced from the hero database is managed separately on the broadcast PC.

For a live draft design, open **Draft pick** and insert a **Ban arrow**, **Pick highlight**, **Draft timer**, or **Time bar**. Position each highlight over its hero slot and select the matching side and slot in the Animation inspector. Use **Draft preview** to switch sides or confirm a sample pick. Return the preview to **Off** to continue editing. Distribute the updated Client with packs that use these features.

In the Client match controls, select **Draft**, set the turn length in seconds and choose **Suggested turn**, or choose a phase, side and empty slot numbers and press **Start turn**. A comma-separated pair such as `1,2` shares one clock. Selecting a hero confirms that slot. Enable **Auto-advance** to start the next suggested turn after all active slots have been confirmed. **Set clock** applies the entered seconds to the current turn. At zero the operator can still record the pick or ban.

## Run a broadcast

Send **MLBB-Client-win-x64.zip** and your signed **.mlbbpack**. The client extracts the entire ZIP, starts **MLBB.Client.exe**, chooses **Import signed pack**, then uses **Match** to set up teams and open the live controls. **Heroes**, **Overlay packs**, and **Bracket** are always available in the top navigation. In OBS, use the address in **Connections**. The client defaults to port 5056 and stores data in `%APPDATA%\MlbbOverlayClient` so the two editions can run on one PC with separate libraries.

## Match day

Use **Preflight** in Match controls to check teams, hero artwork, installed graphics, and the OBS browser input. Paste the full URL from **Connections** into the OBS Browser Source. The `source=Program` query identifies the browser page in the controller. A rendered receipt means the browser drew the graphic. The OBS WebSocket check also reports the current program scene and whether the matching input is active.

Result, MVP, ads, and custom persistent graphics go to **Next**. Review them and select **Take** (Ctrl+Enter by default), or select **Discard**. The Current output preview shows the same base and event layers as the broadcast browser source. Draft changes and short in-game events go directly to output.

Select **Start rehearsal** to use the same controls on a sample match with a private output preview. The live match and its saved data are preserved. **End rehearsal** returns to the live match. **Recent actions** shows the last 20 actions, including draft edits and corrections. Use **Undo draft edit** for the last pick or ban change, **Correct last event player** for a kill or objective cue, and **Record / correct winner** for the current game's series point.

In **Bracket**, pick the series format and select **Open match** on a fixture. The Client loads matching saved teams and opens Team setup if roster details are missing. Record a winner after each game and select **Next game** to swap sides and open a fresh draft. When a team wins the series, return to the fixture and select **Publish**. **Stage next match** stages the next ready pairing when one is available.

In Admin, use the preview selector to check long names, missing artwork, and both draft sides. **Check pack** reports missing files, empty designs, canvas bounds, and draft features that require the matching Client. The same checks appear before export if there are findings.

## Observer stats

On the Client PC, set up **Tesseract 5** with the English language data and an **FFmpeg** build with DirectShow input. In Match controls, open **Observer stats…** and enter the executable paths or use the names on PATH. [Tesseract Windows installation](https://tesseract-ocr.github.io/tessdoc/Installation.html#windows)

1. For a dry run, **Start rehearsal** first. In **Observer stats…**, choose **Scoreboard open**, press **Open sample**, then **Read open frame**. Select **Accept gold pair** to publish `36.4k` and `33.7k` together. Select a tower row and press **Accept selected** to review the absolute count. The rehearsal browser URL has `?mode=rehearsal`.
2. Expand **Confirm scoreboard row mapping for this game**. The numbers are the player slots in Team setup. Enter each side's five slot numbers in the order they appear on the scoreboard and press **Confirm rows**. For example, `2,1,3,4,5` assigns the first scoreboard row to player slot 2. Review and accept each row you want to publish. Confirm again after a game or side change.
3. Try **New gold**, **Scoreboard hidden**, **Replay**, and **HUD missing**. Read each frame after opening it. Hidden or rejected readings keep the last accepted value and time. Readings turn stale after 20 seconds without a new accepted observation, or as soon as a newer scan sees the corresponding crop missing or unreadable. Select a stat and use **Apply value** to enter a correction. Before the row mapping is confirmed, manual K/D/A rows refer directly to the listed player slots.
4. For the approved feed, use **Use saved layout**, **Find devices**, and select its DirectShow capture device. Use **Capture device frame** to see the full frame. Select a region in the review grid and drag its crop on the frame. Configure the live, replay, and scoreboard marker crops around stable text, then enter that exact text. Pick whether the displayed tower counters count **Destroyed** or **Remaining** towers and set the maximum. **Save layout** stores the profile locally. An image opened from disk can also be used to calibrate crops.
5. Use **Read open frame** for a single frame or **Start device scans** for continuous review. Device scans take a new frame after a three-second pause between scans. Pick a live marker that disappears or changes during replays, and a replay marker that reliably identifies the replay. OCR accepts positive live-marker evidence and holds updates if it detects the replay marker or cannot read the live marker. Use **Stop device scans** when the feed changes or you want to enter values manually. Images opened from disk can supply accepted OCR readings in rehearsal.

In Admin, add a text layer and use **Bindings** to find `live.blue.gold`, `live.red.towers`, `live.blue.slot1.kda`, or the corresponding `.kills`, `.deaths`, and `.assists` bindings. The editor previews sample values and saves the binding as text such as `{live.blue.gold}`. Add `.status` or `.updatedAt` to the gold, towers, or combined K/D/A binding to show its verification status or UTC observation time. `live.blue.towersMode` and `live.red.towersMode` identify the accepted tower counter's meaning. Unknown values display as an em dash. Export and import the design with the usual signed-pack workflow, then take the graphic to the intended output. Browser refresh and reconnect restore eligible readings while the Client is running. A new game starts with unknown readings.

## Publisher key

Both editions embed the public certificate in **PackPublisher.cer**. Admin export uses the matching private key in the publisher's **Current User → Personal → Certificates** store. To back it up or move the Admin edition to another Windows account, open **certmgr.msc**, select **MLBB Overlay Pack Publisher**, choose **All Tasks → Export**, include the private key, and protect the PFX with a password. Store the PFX and password privately. On the new publisher account import the PFX into **Current User → Personal**.

The client verifies the RSA-PSS/SHA-256 signature before reading designs or installing assets. The signature identifies the publisher and covers the complete ZIP payload. Any client with the same public certificate can import the same signed pack.
