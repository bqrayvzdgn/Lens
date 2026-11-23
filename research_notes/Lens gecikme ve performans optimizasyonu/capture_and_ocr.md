# Screen capture and OCR techniques for reading game subtitles reliably and cheaply on Windows (state: November 2026)

Research date: 2026-11-18. Target: Windows 11, .NET 10 WPF, no injection, free and offline. Reference hardware of the app under study: Ryzen 5 5500, 16 GB RAM, Radeon RX 6600 (no NPU). None of the published numbers below were measured on that hardware; the source hardware is named next to each number.

Reading guide: "Cited Findings" are things a fetched source actually says. "Inferences" are my own reasoning or general background knowledge that I could not attach to a fetched source in this session, and are labelled as such. "Gaps" are things I looked for and did not find.

---

## 1. Capture APIs: GDI BitBlt vs DXGI Desktop Duplication vs Windows.Graphics.Capture (WGC)

### Takeaway
No rigorous published benchmark compares the three APIs for a small region of a borderless game; forum evidence says BitBlt and WGC cost about the same, Desktop Duplication (DDA) sometimes hurts game performance and has open problems on Windows 11 24H2+, and BitBlt can return stale frames in some games. WGC always hands over the whole window/monitor surface (no native sub-rectangle), but the app can copy and read back only the 1536x150 band, and Windows 11 24H2 (build 26100) added `MinUpdateInterval` and dirty-region reporting, which are present in the API surface but essentially undocumented.

### Cited Findings

**WGC behaviour and API surface**
- WGC frames are `Direct3D11CaptureFrame` objects exposing `ContentSize`, `Surface` and `SystemRelativeTime` (QPC time); they arrive through `Direct3D11CaptureFramePool.FrameArrived`, "this event fires every time a new frame is available", or can be pulled with `TryGetNextFrame` — [Microsoft Learn: Screen capture (updated 2026-08)](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture)
- WGC cannot be asked for a sub-rectangle: "The underlying Direct3D surface is always the size specified when creating (or recreating) the Direct3D11CaptureFramePool. If content is larger than the frame, the contents are clipped to the size of the frame." Microsoft recommends that "applications copy out a sub-rect using the ContentSize property" — [Microsoft Learn: Screen capture](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture)
- OBS Studio does exactly this crop on the GPU: it receives the full frame and, when only the client area is wanted, calls `context->CopySubresourceRegion(...)` with a `D3D11_BOX client_box` as source box; otherwise `CopyResource` for the whole frame — [OBS source: libobs-winrt/winrt-capture.cpp](https://raw.githubusercontent.com/obsproject/obs-studio/master/libobs-winrt/winrt-capture.cpp)
- OBS creates the capture item without the picker UI through `IGraphicsCaptureItemInterop` (`CreateForWindow` for an HWND, `CreateForMonitor` for an HMONITOR), uses `Direct3D11CaptureFramePool::Create` (not `CreateFreeThreaded`) with 2 buffers, sets `session.IsBorderRequired(false)` after requesting Borderless access, and sets `IsCursorCaptureEnabled` (it disables WGC cursor capture when possible). It does not use `MinUpdateInterval`, `DirtyRegionMode` or `IncludeSecondaryWindows` — [OBS source: winrt-capture.cpp](https://raw.githubusercontent.com/obsproject/obs-studio/master/libobs-winrt/winrt-capture.cpp)
- `GraphicsCaptureSession` properties as of the July 2026 docs: `IsCursorCaptureEnabled` (added in Windows 10 2004 / SDK 19041), `IsBorderRequired`, `IncludeSecondaryWindows`, `MinUpdateInterval`, `DirtyRegionMode`, `ConfigurationIteration`. The last three have no description text at all on the reference page — [Microsoft Learn: GraphicsCaptureSession](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscapturesession)
- `IsBorderRequired` requires Windows build 10.0.20348 or later (so every Windows 11 build has it) — [Microsoft Learn: IsBorderRequired](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscapturesession.isborderrequired)
- `MinUpdateInterval` is a `TimeSpan` get/set property that exists only in the `winrt-26100` and later monikers (Windows 11 24H2+); the reference page contains the signature and no remarks — [Microsoft Learn: MinUpdateInterval](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscapturesession.minupdateinterval)
- `GraphicsCaptureDirtyRegionMode` has two values, `ReportOnly = 0` and `ReportAndRender = 1`, also 26100+ only (UniversalApiContract 1245184), with empty descriptions — [Microsoft Learn: GraphicsCaptureDirtyRegionMode](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscapturedirtyregionmode)
- Only field evidence on `MinUpdateInterval` semantics: a Lossless Scaling developer reports that on 144 fps content 25 ms yields about 40 fps and 17 ms about 60 fps of captured frames; values from 0 up to (not including) 1 ms limited capture to about 50 fps, while exactly 1000 µs gave 144 fps; the default is 0. The repository owner (robmikh; the page itself does not state his affiliation) answered "I'm not able to reproduce what you've described". The reporter states "there is essentially no documentation for the new 26100 APIs". Issue opened 2024-10, still open when fetched — [robmikh/Win32CaptureSample issue #82](https://github.com/robmikh/Win32CaptureSample/issues/82)
- Same issue, measured on the reporter's machine (144 Hz primary display, hardware not specified): with the game paused WGC delivered all 144 frames; with the game running at about 50 % GPU load, captured frames fell to about 100 fps. So WGC delivery rate degrades under GPU contention — [Win32CaptureSample issue #82](https://github.com/robmikh/Win32CaptureSample/issues/82)
- Feature detection is needed for the newer members: the Rust `wgc` crate and Chromium's WebRTC capturer probe `IsBorderRequired`, `MinUpdateInterval` and `DirtyRegionMode` with `ApiInformation.IsPropertyPresent` / contract-version checks before use — [wgc crate capabilities.rs](https://docs.rs/crate/wgc/latest/source/src/capabilities.rs); [libwebrtc wgc_capturer_win.cc](https://arai.searchfox.org/firefox-main/source/third_party/libwebrtc/modules/desktop_capture/win/wgc_capturer_win.cc)

**HDR**
- On systems with Windows HD Color enabled, capturing into `B8G8R8A8_UNORM` can overclip ("the captured content looks washed out"); Microsoft recommends `R16G16B16A16_FLOAT` end to end plus tone mapping when HDR content is captured — [Microsoft Learn: Screen capture](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture)
- OBS selects `DXGI_FORMAT_R16G16B16A16_FLOAT` only when the window's monitor is HDR, otherwise `DXGI_FORMAT_B8G8R8A8_UNORM` — [OBS source: winrt-capture.cpp](https://raw.githubusercontent.com/obsproject/obs-studio/master/libobs-winrt/winrt-capture.cpp)
- DDA's classic path: "The format of the desktop image is always DXGI_FORMAT_B8G8R8A8_UNORM no matter what the current display mode is" — [Microsoft Learn: Desktop Duplication API](https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/desktop-dup-api)

**Desktop Duplication (DDA)**
- DDA delivers the whole desktop image of one output as a DXGI surface via `IDXGIOutputDuplication::AcquireNextFrame`, plus dirty rectangles ("areas of the desktop image that the operating system updated since you processed the previous desktop image") and move rectangles; the app must handle `DXGI_ERROR_ACCESS_LOST` and `DXGI_ERROR_WAIT_TIMEOUT` — [Microsoft Learn: Desktop Duplication API](https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/desktop-dup-api)
- DDA accumulates updates until the app asks for them and the OS keeps a side copy of the composed frame, so capture frequency is set by how often the app calls `AcquireNextFrame` — [Stack Overflow answer (mirror), "DXGI desktop duplication screen capture speed"](https://kiwix.lema.org/stackoverflow.com_en_all_2023-11/questions/48278207/dxgi-desktop-duplication-screen-capture-speed)
- Anecdotal: one OBS user found that DXGI Desktop Duplication "ruins performance on games" while the WGC method ran fine — [OBS forum thread 154062](https://obsproject.com/forum/threads/using-capture-method-dxgi-desktop-duplication-ruins-performance-on-games.154062)
- The Lossless Scaling developer says DDA "performed better before it broke in 24H2" (refers to Win32CaptureSample issue #83) — [Win32CaptureSample issue #82](https://github.com/robmikh/Win32CaptureSample/issues/82)
- An OBS issue reports Display Capture (both DXGI and WGC methods) freezing on exclusive-fullscreen apps on Windows 11 24H2+, listed as open — [OBS issue #14021 (mirror)](https://obs-versions.com/community/issues/14021)

**GDI BitBlt**
- An OBS forum moderator states BitBlt and WGC window capture are the same quality and roughly the same performance (no numbers) — [OBS forum thread 127687](https://obsproject.com/forum/threads/for-capture-method-whats-the-difference-between-bitblt-and-windows-graphics-capture.127687/)
- A user reports BitBlt producing a permanently stale frame for one game (Delta Force) while WGC produced live capture — [OBS forum thread 186837](https://obsproject.com/forum/threads/please-prefer-using-windows-10-capture-method-reather-than-bitblt-when-using-1903-or-newer-windows-version.186837)
- OBS reports say WGC is the only OBS capture method that captures NVIDIA Frame Generation frames; Game Capture and DXGI see only the originally rendered frames — [OBS issue #13719 (mirror)](https://obs-versions.com/community/issues/13719)

**Flip model / independent flip / MPO**
- Independent Flip means DWM steps back and the game presents straight to the display; Composed Flip is the less efficient path with extra copies/composition. Drawing something on top of the game (example given: the Windows volume overlay) can push a game from independent flip into composed flip — [Special K wiki: Presentation Model](https://wiki.special-k.info/Presentation_Model); [Blur Busters forum](https://forums.blurbusters.com/viewtopic.php?p=109173)

**WDA_EXCLUDEFROMCAPTURE**
- Official wording: with `WDA_EXCLUDEFROMCAPTURE` "The window is displayed only on a monitor. Everywhere else, the window does not appear at all." Introduced in Windows 10 2004; on older builds it behaves like `WDA_MONITOR`. The window must be top-level and belong to the calling process. The feature "works only when the Desktop Window Manager (DWM) is composing the desktop". The doc does not enumerate capture APIs — [Microsoft Learn: SetWindowDisplayAffinity](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity)
- Enforcement is in DWM: when building the frame for a capture tool DWM "leaves the flagged window out of it"; PrtSc, Snipping Tool, conferencing screen share and OBS via desktop duplication all come up without the window (article dated 2026-09-03). It fails open where DWM composition is not in play, e.g. Remote Desktop — [IOActive: "The DRM flag that isn't DRM"](https://www.ioactive.com/the-drm-flag-that-isnt-drm/)
- A third-party test on Windows 11 23H2 reports the flagged window absent from GDI BitBlt, DXGI Desktop Duplication and WGC captures; on Windows 11 24H2 `AcquireNextFrame` still wakes up on updates from the hidden window although its pixels are not delivered — [Habr post 1025310](https://habr.com/post/1025310/); a Product Hunt post contains a contradictory sentence claiming exclusion applies only to Desktop Duplication — [Product Hunt post](https://www.producthunt.com/p/jobpath/how-apps-hide-windows-from-screen-capture-and-what-broke-in-macos-15)
- WGC window capture captures the chosen window even when it is occluded or moved — [Lossless Scaling community FAQ: DXGI vs WGC](https://sageinfinity.github.io/docs/FAQ/dxgiwgc)

### Inferences
- (Inference) For this app the practical WGC recipe is: create the item with `IGraphicsCaptureItemInterop.CreateForWindow(gameHwnd)`; frame pool in `B8G8R8A8UIntNormalized`; `IsBorderRequired = false`, `IsCursorCaptureEnabled = false`; on Windows 11 24H2+ set `MinUpdateInterval` to the wanted cadence (use a value >= 1 ms, e.g. 33 ms, because of the sub-1 ms quirk reported in issue #82); in `FrameArrived` do `CopySubresourceRegion` of only the subtitle band into a 1536x150 staging texture and `Map` that. The GPU-to-CPU readback is then about 0.9 MB per frame instead of 8.3 MB for a full 1080p frame.
- (Inference) Capturing the game window (not the monitor) with WGC makes the app's own overlay irrelevant to capture because another top-level window is not part of a window capture, independent of `WDA_EXCLUDEFROMCAPTURE`. With monitor capture, DDA or BitBlt the flag is what removes the overlay; the cited tests say all three honour it on Windows 11.
- (Inference) The 24H2 behaviour "AcquireNextFrame wakes on updates from the hidden window" means a DDA-based design that treats "new frame arrived" as "screen changed" would get false wake-ups each time the overlay repaints; the app's own frame-difference check stays necessary.
- (Inference) An event-driven WGC pipeline can decouple capture cadence from OCR cadence: grab the band every 16-33 ms (cheap copy plus pixel statistics) and run OCR only when the statistics say the text is stable. That is the main route to earlier first-clean-read; GDI polling at 100 ms cannot see the fade curve with enough resolution.
- (Inference) The app's overlay drawn over the game can itself push the game out of independent flip into a composed path (per the Special K / Blur Busters description); this is a cost of the overlay, not of the capture API. Whether an active WGC or DDA session additionally forces composition on current Windows 11 builds was not confirmed by any source found.
- (General knowledge, not verified in this session) From .NET the WinRT types (`Windows.Graphics.Capture`, `Windows.Media.Ocr`) are projected by CsWinRT when the project targets a Windows-versioned TFM such as `net10.0-windows10.0.26100.0`; `IGraphicsCaptureItemInterop` and the D3D11-device-to-`IDirect3DDevice` bridge (`CreateDirect3D11DeviceFromDXGIDevice`) must be declared as COM interop by hand or taken from a wrapper library (e.g. Vortice.Windows). OBS's Game Capture mode hooks the game process, so it is not a model for an anti-cheat-safe app; WGC, DDA and GDI are all out-of-process OS services.
- (Inference) HDR matters for thresholding: with HDR on, an 8-bit capture can clip or wash out, so a fixed "near-white" luminance threshold tuned in SDR may not hold. NFS Heat in SDR on an SDR desktop avoids the issue.

### Gaps
- No published millisecond or CPU/GPU-percent comparison of BitBlt vs DDA vs WGC for a small region of a borderless game was found; all comparisons are forum anecdotes. The app's own GDI numbers are the only measured data.
- No official description of `MinUpdateInterval`, `DirtyRegionMode` (`ReportOnly` vs `ReportAndRender`) or `Direct3D11CaptureFrame.DirtyRegions` semantics exists on Microsoft Learn as of 2026-07/2025-11 page revisions. Whether dirty regions are useful for a game that redraws the whole window every frame is doubtful (everything is dirty) and untested.
- Whether an active WGC/DDA session disables independent flip or MPO for a borderless flip-model game on Windows 11 24H2/25H2: no source found. The direct test is PresentMon's presentation-mode column with and without capture running.
- Variable refresh rate interaction (does capture cadence follow the game's present rate under FreeSync?) not found.
- How GDI `BitBlt` from the screen DC behaves with HDR enabled, and its exact cost path under DWM, not sourced.
- WGC from .NET 10 specifically: no .NET-10-dated Microsoft sample was fetched; the interop notes above are background knowledge.
- The `graphicsCaptureWithoutBorder` capability requirement for unpackaged Win32 apps was not verified (OBS simply requests Borderless access and sets the property).

---

## 2. Pre-processing for subtitles without a background box (including temporal filtering)

### Takeaway
The technique with the clearest pedigree for "static text over moving scenery" is temporal integration: per-pixel minimum (for bright text), averaging, or frame-to-frame stability over several consecutive frames, combined with a white/near-white colour filter and removal of isolated blobs. Published tools and papers describe it qualitatively, but I found no quantified accuracy gain for Windows.Media.Ocr specifically, and the known failure case is a slowly moving bright background (flames) that survives the filter.

### Cited Findings

**Temporal filtering**
- Academic prior art uses temporal information for text enhancement "through multi-frame averaging or time-based minimum pixel search", and treats each pixel's grey-level sequence over time as a feature, caption pixels being the ones with stable intensity; stated limitation: it "cannot deal with special effect moving captions" (paper not read in full; statement taken from the search extract) — [Luo et al., ICME 2002](https://people.eecs.ku.edu/~bluo/download/icme02.pdf)
- A TV-subtitle patent describes static-location methods that exploit the subtitle staying "in the same position for many consecutive frames" and cites "multiple frame verification and high contrast frame averaging to extract clear text from very complex background" — [US 2012/0206567](https://patents.justia.com/patent/20120206567)
- A Microsoft Research paper on caption extraction notes the background "can also be moving or changing, independent of the text" — [MSR: automatic caption extraction in video](https://www.microsoft.com/en-us/research/wp-content/uploads/2016/02/automatic_caption_video.pdf)
- Worked example (OpenCV + Tesseract, 2022): "The subtitle extraction relies on subtitles being static while the background moves." Steps: compare two consecutive frames and keep pixels that stay the same; keep white pixels only; enlarge remaining pixels into blobs and discard isolated white islands; a buffer accumulates later frames onto the last processed frame, which "improves the definition of found text but will introduce ghosting". Subtitle start/stop is detected from the percentage of changed pixels in the region (mode 0) or blob counting (mode 1). Reported failure: "a candle flame is moving behind the subtitles but is not filtered out". No thresholds or accuracy numbers given — [Ivan Rogoz, "Simple Subtitle extractor using OpenCV and Python"](https://warped3.substack.com/p/simple-subtitle-extractor-using-opencv)
- VideoSubFinder's two documented functions are "Autodetection of frames with hardcoded text (hardsub) on video with saving info about timing positions" and "Generation of cleared from background text images" for downstream OCR (FineReader, Subtitle Edit, Google Drive are named). GPLv2, version 6.10, project last updated 2023-05-01. One user review reports about 30 minutes for a 20-minute video on CPU — [SourceForge: VideoSubFinder](https://sourceforge.net/projects/videosubfinder/); [GitHub mirror](https://github.com/SWHL/VideoSubFinder)
- RapidVideOCR is a pipeline Video -> VideoSubFinder -> RapidVideOCR -> SRT/ASS/TXT; its input "must be the path of RGBImages or TXTImages output by VideoSubFinder software", recognition is done by RapidOCR, Apache-2.0. No accuracy or speed numbers — [GitHub: SWHL/RapidVideOCR](https://github.com/SWHL/RapidVideOCR)
- videocr (Tesseract-based) restricts OCR to the bottom half of the frame by default, drops words below `conf_threshold` (default 65) and merges consecutive lines whose Levenshtein ratio exceeds `sim_threshold` (default 90). "It takes 3 minutes on my dual-core laptop to extract a 20 seconds video." It has no image pre-processing parameters — [GitHub: apm1467/videocr](https://github.com/apm1467/videocr)

**Single-frame pre-processing (documented for Tesseract; transferable in principle)**
- Tesseract 4.x/5 expects dark text on a light background ("for 4.x version use dark text on light background"); 3.05 and older tolerated light-on-dark — [Tesseract docs: Improving the quality of the output](https://tesseract-ocr.github.io/tessdoc/ImproveQuality.html)
- Tesseract binarises internally with Otsu, and "the result can be suboptimal, particularly if the page background is of uneven darkness"; Tesseract 5.0.0 "added two new Leptonica based binarization methods" (Adaptive Otsu and Sauvola) — [Tesseract docs](https://tesseract-ocr.github.io/tessdoc/ImproveQuality.html)
- Scale: "Tesseract works best on images which have a DPI of at least 300 dpi"; an x-height of about 20 px or more is the commonly quoted Tesseract rule of thumb — [Tesseract docs](https://tesseract-ocr.github.io/tessdoc/ImproveQuality.html); [AWS IDP OCR image sizing guide (quotes the 20 px x-height rule)](https://aws-solutions-library-samples.github.io/accelerated-intelligent-document-processing-on-aws/ocr-image-sizing-guide)
- Borders: crop "to a text area with reasonable border (e.g. 10 px)"; too-tight crops and very large borders both hurt — [Tesseract docs](https://tesseract-ocr.github.io/tessdoc/ImproveQuality.html)
- Morphology: dilation helps thin strokes, erosion helps bold/bleeding strokes; residual noise after binarisation "can cause accuracy rates to drop" — [Tesseract docs](https://tesseract-ocr.github.io/tessdoc/ImproveQuality.html)
- For a single subtitle line, page-segmentation mode 7 ("Treat the image as a single text line") — [Tesseract docs](https://tesseract-ocr.github.io/tessdoc/ImproveQuality.html)
- Zebra's OCR guidance gives a minimum text height of about 16 px — [Zebra AI Data Capture: TextOCR](https://techdocs.zebra.com/ai-datacapture/4-0/textocr)

**Windows engines**
- `OcrEngine.MaxImageDimension` is the documented upper bound on input size, so upscaling must respect it — [Microsoft Learn: OcrEngine](https://learn.microsoft.com/uwp/api/windows.media.ocr.ocrengine)
- Microsoft's newer text-recognition doc warns: "Characters that are illegible or small in size can generate inaccurate results." — [Microsoft Learn: text recognition in the Windows App SDK (2026-10-01)](https://learn.microsoft.com/en-us/windows/ai/apis/text-recognition)
- Translumo's guidance for game text: "Reducing the capture area decreases the chance of picking up random letters from the background", "Larger frames take longer to process", and for busy backgrounds or unusual fonts it recommends enabling EasyOCR instead of Windows OCR — [GitHub: ramjke/Translumo](https://github.com/ramjke/Translumo)

### Inferences
- (Inference) Why per-pixel MIN fits this case: the subtitle is the brightest thing in its pixels and does not move, so `min over the last N frames` keeps a pixel bright only if it was bright in all N frames; bright scenery moving at racing-game speed almost never satisfies that at the same pixel. A per-pixel median needs more frames and memory for a similar effect; averaging blurs moving background into grey rather than removing it. The flame failure in the cited blog is the limit: locally bright, slowly changing background survives any temporal filter and has to be removed by colour, stroke-width or connected-component rules.
- (Inference) Temporal MIN interacts with fade-in in a useful way: while alpha is rising, the min is dominated by the oldest (dimmest) frame, so a fixed "near-white" threshold on the min image stays empty until N consecutive frames are all near full opacity. The min image therefore doubles as a stability gate. The latency cost is N-1 capture intervals, which only beats "wait for two identical OCR reads at 100 ms" if frames are captured faster than OCR is run (e.g. 3 frames at 33 ms = 66 ms extra).
- (Inference) Suggested order of operations for white, box-less subtitles, to be validated on recorded NFS Heat clips: (1) luminance = min(R,G,B) or a weighted luma, so only desaturated bright pixels pass; (2) temporal MIN over 2-4 frames; (3) fixed high threshold (text is near 255; Otsu/Sauvola are designed for uneven paper and are not obviously better than a fixed threshold here); (4) drop connected components whose height is far from the learned glyph height or that are isolated; (5) invert to black-on-white and add about 10 px padding; (6) upscale only if cap height is below roughly 20-30 px. Feeding a clean binary image should also remove most "scene details read as characters" because those pixels are no longer in the image.
- (Inference) If the game font has a dark outline or drop shadow, requiring a dark neighbour within a few pixels of each bright pixel is a strong additional discriminator between glyphs and bright scenery (headlights, sky); whether NFS Heat's subtitles have such an outline was not checked.
- (General knowledge, unverified here) VideoSubFinder's internals are commonly described as combining consecutive frames and colour/outline filters to produce its "TXTImages"; the fetched project pages do not document the algorithm, so this should not be cited as fact.

### Gaps
- No source quantifies how much inversion, binarisation, upscaling or temporal filtering improves Windows.Media.Ocr accuracy; Microsoft publishes no input guidance for that engine (no recommended text height was found). All numeric guidance above is for Tesseract or other engines.
- VideoSubFinder's actual algorithm and parameters (frame-count requirement, colour filter settings) were not retrievable from the SourceForge/GitHub landing pages; the project website redirected and the Docs folder was not read.
- SubtitleEdit's own handling of burned-in subtitles was not researched beyond its being named as an OCR consumer of VideoSubFinder output.
- The fade-in/fade-out duration of NFS Heat subtitles and whether they have an outline or shadow are unknown; both determine N and the threshold and must be measured from a capture.

---

## 3. Detecting fade-in completion cheaply

### Takeaway
I found no published method specific to detecting the end of a subtitle fade-in; existing screen-translation tools use the same "N consistent readings" approach the app already has. A pixel-statistics plateau detector is a reasoned proposal, not a sourced technique.

### Cited Findings
- Existing tools gate on repeated readings: one OCR overlay tool exposes a "Text Stability Threshold – How many consistent readings needed before translation" — [OCR-Translator user manual](https://tomkam1702.github.io/OCR-Translator/docs/user-manual.html); a Chinese screen-OCR translation script exposes a text-similarity threshold (default 0.70) and a stability frame count (default 3) — [gitee: ai_imagerecognition_translation](https://gitee.com/loadtogitee/ai_imagerecognition_translation)
- Pixel-level change detection is used for subtitle start/stop in at least one extractor: the percentage of changed pixels between frames in the selected region decides when a subtitle appears or disappears — [Ivan Rogoz, 2022](https://warped3.substack.com/p/simple-subtitle-extractor-using-opencv)
- Caption pixels are characterised by temporally stable intensity (per search extract of the paper) — [Luo et al., ICME 2002](https://people.eecs.ku.edu/~bluo/download/icme02.pdf)
- WGC frames carry `SystemRelativeTime` (QPC), giving exact per-frame timestamps for measuring a fade curve — [Microsoft Learn: Screen capture](https://learn.microsoft.com/en-us/windows/uwp/audio-video-camera/screen-capture)
- Translumo claims "Several optimizations reduce system impact and minimize latency between text appearance and translation" but publishes no method or measurement — [GitHub: ramjke/Translumo](https://github.com/ramjke/Translumo)

### Inferences
- (Inference) Plateau detector: per captured band compute (a) count of pixels above a high luminance threshold and (b) a high percentile (e.g. 99th) of luminance among candidate text pixels. During fade-in a pixel's value is roughly `alpha*255 + (1-alpha)*background`, so both statistics rise monotonically and then flatten; declare "opaque" when the count stops growing (change below a few percent across two consecutive samples) and the percentile is near white. Cost is one pass over about 230k pixels, far below the 10-30 ms OCR cost, so it can run at capture rate.
- (Inference) Alpha estimate without knowing the background: on the temporal-MIN image the brightest stable pixels approximate `alpha*255` when the background behind them has been dark at least once in the window, so `alpha ≈ percentile / 255`. This is approximate and breaks over uniformly bright backgrounds, where contrast is poor for OCR anyway.
- (Inference) Combined trigger: OCR once at the first plateau frame and translate immediately if the result passes a plausibility check (section 5); use the second-read agreement only as a fallback when plausibility is borderline. Expected saving relative to the measured 300-1000 ms wait is roughly one to several 100 ms polling intervals; the real figure depends on the game's fade duration and needs measurement.
- (Inference) The same statistics detect fade-out and line change (count collapses or the binary mask's overlap with the previous mask drops), which lets the app stop OCR while a line is merely being held on screen.

### Gaps
- No source measures subtitle fade durations in games or validates a plateau/alpha detector for OCR gating.
- LunaTranslator's automatic-OCR trigger settings (image stability / text similarity thresholds) could not be confirmed from its documentation in this session.

---

## 4. OCR engine alternatives usable from .NET on Windows (free, offline)

### Takeaway
On a Ryzen 5 5500 + RX 6600 (no NPU) the realistic candidates are Windows.Media.Ocr (already fast, no confidence), the Snipping Tool engine `oneocr.dll` (returns word confidence, but an undocumented proprietary DLL you would have to load from the user's own Snipping Tool install), and PP-OCRv5 mobile through ONNX Runtime (Apache-2.0, redistributable, slower). The Windows App SDK `TextRecognizer` is officially NPU-only as of October 2026. No source gives per-image latency on comparable desktop hardware for a 1500x150 crop, so every latency below is from other hardware.

### Cited Findings

**Windows.Media.Ocr (legacy engine)**
- `OcrWord` exposes exactly two properties, `BoundingRect` and `Text`; results are `OcrResult -> Lines -> Words` — [Microsoft Learn: OcrWord (page updated 2025-11)](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrword)
- Microsoft itself calls it "the legacy Windows.Media.Ocr.OcrEngine APIs" and positions the newer AI text recognition as "faster and more accurate" — [Microsoft Learn: text recognition in the Windows App SDK](https://learn.microsoft.com/en-us/windows/ai/apis/text-recognition)

**Windows App SDK / Windows AI `TextRecognizer`**
- Namespace `Microsoft.Windows.AI.Imaging`; API: `TextRecognizer.GetReadyState()`, `EnsureReadyAsync()`, `CreateAsync()`, `RecognizeTextFromImage(ImageBuffer)`; returns lines, words, polygonal `BoundingBox` and a per-word `MatchConfidence` (the sample buckets it at 0.33 / 0.67) — [Microsoft Learn: text recognition (ms.date 2026-10-01)](https://learn.microsoft.com/en-us/windows/ai/apis/text-recognition)
- Hardware: "They run exclusively on devices with a neural processing unit (NPU)" — [Microsoft Learn: text recognition (2026-10-01)](https://learn.microsoft.com/en-us/windows/ai/apis/text-recognition)
- General Windows AI API guidance: "Most APIs require a Copilot+ PC with an NPU. Some APIs also support GPU or CPU execution on non-Copilot+ devices" (per search extract; the per-API hardware table was not read) — [Microsoft Learn: model setup](https://learn.microsoft.com/en-us/windows/ai/apis/model-setup)
- June 2026 press reports describe an experimental Windows App SDK that lets the Language Model APIs run on GPUs starting with NVIDIA RTX 30-series with at least 6 GB VRAM, on Insider builds with Developer Mode; these reports concern language-model APIs, not OCR, and name no AMD GPUs — [Windows Latest, 2026-06-11](https://windowslatest.com/2026/06/11/microsoft-is-killing-the-copilot-pc-advantage-brings-windows-11s-local-ai-to-rtx-30-pcs-with-6gb-vram); [Tom's Hardware](https://tomshardware.com/software/windows/microsoft-is-reportedly-testing-copilot-ai-features-with-discrete-gpus-instead-of-npus-a-feature-available-on-windows-app-sdk-with-a-windows-insider-experimental-channel-build-and-developer-mode-turned-on)

**Snipping Tool engine (`oneocr.dll`)**
- It is the OCR engine embedded in the Windows 11 Snipping Tool; it runs offline and needs three files side by side: `oneocr.dll`, `oneocr.onemodel`, `onnxruntime.dll`, found under `C:\Program Files\WindowsApps\Microsoft.ScreenSketch_<version>_x64__8wekyb3d8bbwe\SnippingTool`. The interface was reverse engineered (input is 8-bit 4-channel pixels); post dated 2025-01-27, tested on Windows 11 23H2 with Snipping Tool 11.2409.25.0 — [b1tg: win11-oneocr](https://b1tg.github.io/post/win11-oneocr)
- Output via the Python wrapper: full text, `text_angle`, lines with bounding quadrilaterals, and words each with `bounding_rect` and a `confidence` value (about 0.98 in the example). Wrapper licence MIT, version 1.0.12 released 2026-02-22; the user must obtain the Microsoft files themselves — [PyPI: oneocr](https://pypi.org/project/oneocr/)
- A .NET wrapper exists on NuGet (`Starshot.OneOcr` 0.2.0), described as falling back to Windows.Media.Ocr when OneOCR is unavailable (per search extract; package page not read) — [NuGet: Starshot.OneOcr](https://www.nuget.org/packages/Starshot.OneOcr); a Rust binding also exists — [oneocr-rs](https://lib.rs/crates/oneocr-rs)

**PaddleOCR PP-OCRv5 / PP-OCRv4 (ONNX or Paddle Inference)**
- Published model-only inference times on Intel Xeon Gold 6271C @ 2.60 GHz, FP32, 8 threads ("normal" / "high-performance" mode), excluding pre- and post-processing, detection input size not stated:
  - Detection `PP-OCRv5_mobile_det`: Hmean 79.0 %, CPU 57.77 / 28.15 ms, 4.7 MB; `PP-OCRv4_mobile_det`: 63.8 %, 56.60 / 20.79 ms, 4.7 MB; `PP-OCRv5_server_det`: 83.8 %, 383.15 ms, 84.3 MB — [PaddleOCR docs: text detection module](https://www.paddleocr.ai/latest/en/version3.x/module_usage/text_detection.html)
  - Recognition (per text line) `PP-OCRv5_mobile_rec`: 81.29 % accuracy, CPU 21.20 / 5.32 ms, 16 MB; `en_PP-OCRv5_mobile_rec`: 85.25 % on PaddleOCR's own English set, 7.5 MB, no timing published; `en_PP-OCRv4_mobile_rec`: 70.39 %, 17.20 / 4.18 ms, 7.5 MB; `PP-OCRv5_server_rec`: 86.38 %, 31.21 ms, 81 MB — [PaddleOCR docs: text recognition module](https://www.paddleocr.ai/latest/en/version3.x/module_usage/text_recognition.html)
- End-to-end benchmark, 60 images of 1180x92 px (close to a subtitle band), PP-OCRv5 mobile det + rec + textline-orientation classifier, on Intel Core Ultra 9 285K, Windows 11 25H2, post dated 2026-05-12. Total times: PaddleSharp 3.0.1 (Paddle Inference CPU) 48.18 s; PaddleOCR 3.5.0 Python 62.67 s; RapidOCR 3.8.1 Python with OpenVINO 17.96 s; RapidOCRSharpOnnx 1.0.0 (C#, ONNX Runtime + OpenVINO EP) 9.24 s. Dividing by 60 (my arithmetic) gives about 803, 1044, 299 and 154 ms per image. Memory, thread settings and whether model load is included are not stated — [cnblogs: high-performance PaddleOCR ONNX Runtime C# implementation](https://www.cnblogs.com/luoht/p/20026520); library: [meloht/RapidOCRSharpOnnx](https://github.com/meloht/RapidOCRSharpOnnx)
- .NET binding PaddleSharp (`Sdcb.PaddleInference` + PaddleOCR): Apache-2.0; recommended runtime package `Sdcb.PaddleInference.runtime.win64.mkl`; device options described as Mkldnn "generally fast", Openblas "slower, but dependencies file smaller and consume lesser memory", Onnx "pretty fast and consume less memory", Gpu "Much faster but relies on NVIDIA GPU and CUDA" — [GitHub: sdcb/PaddleSharp](https://github.com/sdcb/PaddleSharp)
- RapidVideOCR / RapidOCR are Apache-2.0 — [GitHub: SWHL/RapidVideOCR](https://github.com/SWHL/RapidVideOCR)

**Tesseract 5**
- Needs dark-on-light input, benefits from single-line mode (PSM 7), supports dictionary on/off (`load_system_dawg`, `load_freq_dawg`) and character whitelists; added Adaptive Otsu and Sauvola binarisation in 5.0.0 — [Tesseract docs](https://tesseract-ocr.github.io/tessdoc/ImproveQuality.html)
- Throughput data point for unfiltered video frames: 3 minutes for a 20-second video on a dual-core laptop (frame count and resolution not given) — [GitHub: apm1467/videocr](https://github.com/apm1467/videocr)

**EasyOCR**
- In Translumo, EasyOCR requires an NVIDIA GPU with CUDA SDK 11.8, 8 GB RAM and at least 5 GB of storage, and is slower than Windows OCR but better on unusual fonts and busy backgrounds; Windows OCR is Translumo's recommended default (Windows 10 build 19041+, 2 GB RAM). Translumo is Apache-2.0 — [GitHub: ramjke/Translumo](https://github.com/ramjke/Translumo)

### Inferences
- (Inference) `TextRecognizer` is not usable on the reference machine (no NPU) and cannot be the baseline engine for a general-audience game tool in late 2026; it is worth an optional code path only for Copilot+ PCs.
- (Inference) `oneocr.dll` is the most interesting upgrade for accuracy plus confidence on ordinary hardware, with real risks: undocumented ABI that can change with any Snipping Tool update, no licence to redistribute the DLL or model (the app would have to locate them in the user's installed Snipping Tool package at run time), and no published latency. It should be treated as an optional, feature-detected engine with Windows.Media.Ocr fallback, which is the design the `Starshot.OneOcr` package describes.
- (Inference) For PP-OCRv5 the subtitle use case allows skipping the detection model: the app already knows the band, and a cheap projection-profile crop yields the line, so only the recognition model runs. On the published Xeon numbers that is about 5-21 ms per line model-only versus about 33-79 ms for det + rec (my sums). The Ryzen 5 5500 (6 cores, Zen 3) is not the same class as either an 8-thread Xeon Gold 6271C or a Core Ultra 9 285K, and the game is competing for CPU, so these are order-of-magnitude indications only.
- (Inference) The cnblogs end-to-end numbers (154-1044 ms per 1180x92 image on a flagship CPU) are far worse than the app's measured 10-30 ms for Windows.Media.Ocr, so swapping the primary engine to PaddleOCR would make cost objective (c) worse unless detection is skipped and thread count is capped; its value is as a second opinion on frames that fail plausibility, or as a rec-only model.
- (Inference) EasyOCR (Python/PyTorch, CUDA-centric) and Tesseract (slower, sensitive to background, needs binarised input) are poor fits for an AMD-GPU machine running a game; Tesseract's one advantage is per-word confidence in a fully open, redistributable package.
- (Inference) Running any ONNX model on the GPU (DirectML) would contend with the game for the RX 6600; CPU execution with 1-2 threads is the safer default for "keep cost low while a game is running".

### Gaps
- No per-image latency or memory figures for any engine on a Ryzen 5 5500-class CPU and a ~1500x150 crop; no memory figures at all in the sources read.
- No independent accuracy comparison of Windows.Media.Ocr vs oneocr vs PP-OCRv5 vs Tesseract 5 on game subtitles or scene text; PaddleOCR's accuracy figures are on its own datasets, and the only oneocr "accuracy" numbers found measure agreement with the DLL, not ground truth.
- oneocr.dll: no latency data, no language list, no statement from Microsoft on third-party use; current DLL/model compatibility with late-2026 Snipping Tool builds not verified.
- Whether the OCR `TextRecognizer` gained GPU/CPU support on non-Copilot+ PCs after October 2026 is unknown; the page fetched still says NPU-only.
- Tesseract 5 .NET wrapper status for .NET 10 and Tesseract single-line latency were not researched.
- `en_PP-OCRv5_mobile_rec` has no published CPU timing.

---

## 5. Rejecting garbage: OCR confidence, plausibility scoring, consensus

### Takeaway
Windows.Media.Ocr gives no confidence value (verified against the current API reference), so garbage rejection there must come from outside the engine: language plausibility and cross-frame consensus. Engines that do expose confidence are `TextRecognizer` (`MatchConfidence`, NPU-only), `oneocr.dll` (per-word confidence) and Tesseract (per-word confidence, used by videocr with a default cut-off of 65).

### Cited Findings
- `OcrWord` has only `BoundingRect` and `Text`; there is no confidence member on `OcrWord`, and the documented result hierarchy (`OcrResult`, `OcrLine`, `OcrWord`) offers none — [Microsoft Learn: OcrWord](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrword)
- `RecognizedWord.MatchConfidence` exists in the Windows App SDK API (sample thresholds 0.33 and 0.67), NPU-only — [Microsoft Learn: text recognition](https://learn.microsoft.com/en-us/windows/ai/apis/text-recognition)
- oneocr returns a per-word `confidence` — [PyPI: oneocr](https://pypi.org/project/oneocr/)
- videocr: "Words with lower confidence than this value will be discarded" (default 65, Tesseract confidence) and "Subtitle lines with larger Levenshtein ratios than this threshold will be merged together" (default 90) — [GitHub: apm1467/videocr](https://github.com/apm1467/videocr)
- Translumo runs several OCR engines at once and "uses a machine learning model to score each OCR result and selects the best one" (repository tagged `mlnet`; model not described) — [GitHub: ramjke/Translumo](https://github.com/ramjke/Translumo)
- Other screen translators gate on consistency: a consistent-readings count before translation — [OCR-Translator user manual](https://tomkam1702.github.io/OCR-Translator/docs/user-manual.html); text similarity 0.70 with 3 stable frames — [gitee: ai_imagerecognition_translation](https://gitee.com/loadtogitee/ai_imagerecognition_translation)
- Tesseract uses word dictionaries by default and recommends disabling them only when "most of your text isn't dictionary words" — [Tesseract docs](https://tesseract-ocr.github.io/tessdoc/ImproveQuality.html)

### Inferences
- (Inference) A cheap plausibility score for English subtitle lines can stand in for confidence. Signals, all O(length): share of characters outside the expected English subtitle set (the sample garbage "N@Wgetiidöi hatlaPtop- can' • råcÅ us!-" contains ö, å, Å, •, @, which en-US dialogue almost never does); share of tokens found in a word list of 20-50k English words plus a learned per-game list of names; mid-word capitals ("hatlaPtop"); character-trigram log-probability per character against an English model; token length distribution. A clean line scores high on the very first read, so it can be released without waiting for a repeat; a fading-frame read scores low and is held.
- (Inference) Consensus should be fuzzy rather than exact: accept when normalised Levenshtein similarity to the previous read is above about 0.9 (videocr's default merge threshold), and when reads differ, vote per word across the last 2-3 reads, preferring dictionary-valid variants. This also absorbs single-character flicker caused by the moving background.
- (Inference) Word geometry from Windows.Media.Ocr is a usable confidence proxy: words whose `BoundingRect` height or baseline deviates from the line's median, or that lie outside the horizontally centred text block, are likely scene noise and can be dropped before scoring.
- (Inference) Translumo's approach (several engines plus a learned scorer) confirms the pattern "score results, do not trust any single read", but running several engines per frame conflicts with the low-cost goal; a scorer over one engine's output is the cheaper equivalent.

### Gaps
- No published evaluation of dictionary or n-gram plausibility filters on game-subtitle OCR; thresholds must be tuned on recorded samples.
- Translumo's scoring model (features, training data) is not documented on its README.
- Whether Windows.Media.Ocr has any undocumented confidence channel was not investigated beyond the public API reference.

---

## 6. Distinguishing subtitles from other on-screen text generically

### Takeaway
Sources support three generic cues: fixed position over many consecutive frames, placement in the lower part of the frame, and bounded line length/duration conventions (professional subtitles: at most two lines, at most 42 characters per line, up to 17-20 characters per second). Centre alignment, font-height/baseline consistency and colour consistency are reasonable heuristics, but I found no source that validates them for games.

### Cited Findings
- Static-location subtitle detection relies on the subtitle staying "in the same position for many consecutive frames" — [US 2012/0206567](https://patents.justia.com/patent/20120206567)
- videocr assumes subtitles are in the lower half: "By default, only the bottom half of each frame is used for OCR" — [GitHub: apm1467/videocr](https://github.com/apm1467/videocr)
- Professional English subtitle conventions: "42 characters per line", "Maximum two lines", reading speed "Up to 20 characters per second" for adult programmes and "Up to 17 characters per second" for children's — [Netflix English Timed Text Style Guide](https://partnerhelp.netflixstudios.com/hc/en-us/articles/217350977-English-Timed-Text-Style-Guide)
- A smaller capture area reduces random letters picked up from the background — [GitHub: ramjke/Translumo](https://github.com/ramjke/Translumo)
- White-pixel filtering plus removal of isolated blobs is used on the assumption that "most subtitles are white" and that islands away from the text are not part of the subtitle font — [Ivan Rogoz, 2022](https://warped3.substack.com/p/simple-subtitle-extractor-using-opencv)
- Windows.Media.Ocr returns per-word bounding rectangles (`BoundingRect`), which is the data needed for height, baseline and centring checks — [Microsoft Learn: OcrWord](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrword)

### Inferences
- (Inference) A generic subtitle classifier over OCR line boxes can combine: horizontal centre of the line within a few percent of the capture-area (or learned) centre; line height within about ±15 % of a learned per-game value; consistent baseline rows for line 1 and line 2; at most two lines; text colour statistics matching the learned subtitle colour; and lifetime consistent with reading speed (a line of n characters should persist at least about n/20 s). HUD elements (speed, timers, minimap labels) fail the centring, lifetime or change-rate tests: numbers that change every frame are never stable, and static HUD labels persist far longer than any subtitle.
- (Inference) Learning the profile from the first few confirmed subtitle lines of a session (row band, glyph height, colour) and then shrinking the OCR region to that band lowers both false text and OCR time, in line with the Translumo capture-area advice and the app's own measurement that the narrow band is 3x cheaper than the search area.
- (Inference) The "0.7 to 7 s persistence" window in the task brief matches common subtitling practice but was not confirmed from a fetched source; the Netflix page fetched does not state minimum/maximum duration (it defers to a general-requirements article).

### Gaps
- No study or tool documentation was found that evaluates generic subtitle-vs-HUD discrimination in games.
- Minimum/maximum subtitle duration conventions were not confirmed from a primary source in this session.
- How RSTGameTranslation, LunaTranslator and Capture2Text select or stabilise text regions was not established: LunaTranslator's docs found only describe pausing automatic OCR, and the other two projects were not reached.
