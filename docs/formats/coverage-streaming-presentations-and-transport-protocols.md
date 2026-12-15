# Streaming presentations and transport protocols

<!-- Generated from catalog.csv, checks.csv and cases.csv. -->

[Format catalog and legend](README.md#streaming-presentations-and-transport-protocols)

| ID | Format / variant | Extensions | Operations | Tier | Scope / sources | Comparisons |
| --- | --- | --- | --- | :---: | --- | --- |
| <a id="hls-ts-vod"></a>`hls-ts-vod` | HLS — VOD MPEG-TS media playlists | .m3u8 | R □ · W ◐ | A | Current writer supports stream copy and supported AVC/AAC encoding; no general HLS reader. [hls](sources.md#hls) | [hls-segment-30m](../performance/streaming-heavy.md#hls-segment-30m) |
| <a id="hls-master"></a>`hls-master` | HLS — Master playlists and rendition groups | .m3u8 | R □ · W ◐ | A | Current writer prepares supported video/audio variants and measured transport output. [hls](sources.md#hls) | — |
| <a id="hls-live"></a>`hls-live` | HLS — Live/event playlists and discontinuities | .m3u8 | R □ · W □ | A | [hls](sources.md#hls) | — |
| <a id="hls-fmp4"></a>`hls-fmp4` | HLS — Fragmented MP4 segments | .m3u8 .m4s | R □ · W ◐ | A | Indexed AVC/AAC copy and independently encoded AVC/AAC intervals. [API](../hls-on-demand.md). [hls](sources.md#hls), [iso-bmff](sources.md#iso-bmff) | [Streaming performance for ordinary workloads (8)](../performance/streaming.md#hls-cold-transcode-scaled-720p), [Streaming performance for heavy workloads (17)](../performance/streaming-heavy.md#hls-cold-transcode-cuts-1080p), [Streaming optimization measurements (31)](../performance/streaming-optimizations.md#hls-cavlc-grouped-decode-1280x720) |
| <a id="hls-lowlatency"></a>`hls-lowlatency` | HLS — Low-latency parts and blocking reload | .m3u8 | R □ · W □ | B | [hls](sources.md#hls) | — |
| <a id="hls-encryption"></a>`hls-encryption` | HLS — Declared encryption and key handling | .m3u8 | R □ · W □ | B | Encryption is separate from codec support and external rights-management systems. [hls](sources.md#hls) | — |
| <a id="dash-static"></a>`dash-static` | MPEG-DASH — Static MPD and segment addressing | .mpd | R □ · W □ | B | [dash](sources.md#dash) | — |
| <a id="dash-dynamic"></a>`dash-dynamic` | MPEG-DASH — Dynamic presentations and updates | .mpd | R □ · W □ | B | [dash](sources.md#dash) | — |
| <a id="cmaf"></a>`cmaf` | CMAF — Fragmented media constraints and switching | .cmfv .cmfa .m4s | R □ · W □ | B | CMAF is a constrained media format, not another video codec. [iso-bmff](sources.md#iso-bmff), [dash](sources.md#dash), [hls](sources.md#hls) | — |
| <a id="rtp-rtcp"></a>`rtp-rtcp` | RTP / RTCP — Packet transport and media clocks | — | R ◐ · W ◐ | B | SRTP and SRTCP with AES-CM (128/192/256), AES-f8 (128) and AES-GCM (128/256) in both directions, RTP sequence reordering and clock rollover, RTCP sender and receiver reports, SDES CNAME, BYE reception, Generic NACK, PLI, FIR, RTX, transport-wide arrival feedback, sender pacing and adaptive rate targets. H.264, HEVC, VP8, VP9, AV1, JPEG types 0/1/64/65 and L16 in both directions. AAC MPEG-4 Generic, single-layer LATM, G.711/G.722/G.726/G.729 and Opus input. [rtp](sources.md#rtp) | — |
| <a id="rtsp"></a>`rtsp` | RTSP — Session control and media setup | — | R ◐ · W □ | B | RTSP 1.0 input with SDP track selection, interleaved TCP and unicast UDP, Basic and Digest authentication, TLS with interleaved TCP and optional per-track MIKEY, RTSP tunneling over HTTP and HTTPS, RTCP sender clock correlation, periodic receiver reports, negotiated AVPF unicast UDP loss recovery, periodic or requested transport-wide feedback and packet or decoder access. [rtp](sources.md#rtp) | — |
| <a id="rtmp"></a>`rtmp` | RTMP — Chunked media transport | — | R □ · W □ | C | [flv](sources.md#flv), [discovery](sources.md#discovery) | — |
| <a id="srt-transport"></a>`srt-transport` | SRT transport — Reliable low-latency transport | — | R □ · W □ | C | SRT transport is unrelated to SubRip .srt subtitle files. [discovery](sources.md#discovery) | — |
