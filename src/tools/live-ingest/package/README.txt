MMI Live Ingest - Mac Mini capture station
==========================================

This package streams the Mac Mini's audio input (the feed from the Legislature mixer, a scrum, or
another official event) to MMI Live Events. MMI only records and transcribes it while an editor
has a live event running; the rest is discarded.

What you need
-------------
- A Mac Mini with macOS 12 (Monterey) or later, Intel or Apple Silicon.
- The audio feed connected to its audio input. Mac Minis from 2018 on have no line input: use a
  USB audio interface.
- Internet access to the MMI servers over HTTPS (port 443).
- An ingest key. An MMI administrator creates it in the MMI Editor: Content Configuration >
  Live Sources > add a source for this Mac. The key is shown once; have it ready to paste.

Install
-------
1. Unzip the package (double-click the .zip).
2. Double-click "Install MMI Live Ingest.command".
   If macOS says it cannot be opened because it is from an unidentified developer: right-click
   (or Control-click) the file, choose Open, then Open again.
3. Answer the questions:
   - the MMI environment (Production unless told otherwise),
   - the ingest key (nothing is shown while you paste it; the installer checks it with MMI),
   - the audio input to capture.
4. When macOS asks whether Terminal may use the microphone, click Allow. The installer records
   five seconds to check that sound is coming in.
5. When macOS asks whether "MMI Live Ingest" may access the microphone, click OK, then press
   Return in the installer. This is the background capture; without it MMI receives silence.

The installer needs no administrator password. It installs into your user account:
  ~/Library/Application Support/MMI Live Ingest   FFmpeg, the capture script, the configuration
  ~/Library/Logs/MMI Live Ingest                  the log
and starts the capture. It starts again by itself after a crash or a restart of the Mac.

Set up the Mac
--------------
- System Settings > Energy (or Energy Saver): prevent automatic sleeping, and turn on
  "Start up automatically after a power failure".
- System Settings > Users & Groups: turn on automatic login for the user that runs the capture
  (the capture runs while that user is logged in).
- System Settings > Privacy & Security > Microphone: "MMI Live Ingest" must be on (Terminal is
  only needed for the installer's test).

Check, change or remove it
--------------------------
Double-click "Install MMI Live Ingest.command" again. It shows whether the capture is running and
the end of its log, and offers to change the configuration, update, restart, stop or uninstall.

In the MMI Editor, the live source's "Last audio" time shows whether MMI is receiving the audio.

Problems
--------
- "The server rejected the key": the key was replaced or the live source was disabled. Ask an
  MMI administrator for the current key and choose "Change the configuration".
- The input is silent: check the cable, the mixer output level and the chosen input.
- MMI receives silence, or FFmpeg could not open the audio input: turn on "MMI Live Ingest" in
  Privacy & Security > Microphone (see above), then Restart.
- The input level in System Settings > Sound > Input should peak at about two-thirds; at the
  maximum the audio distorts.
- Last audio is old in MMI: check the network or proxy to the MMI server, then the log.

FFmpeg is included under the GNU GPL version 3; see the licenses folder.
