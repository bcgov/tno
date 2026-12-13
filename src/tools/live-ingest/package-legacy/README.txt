MMI Live Ingest for older Macs (OS X 10.7 Lion to macOS 11 Big Sur)
====================================================================

This package streams the Mac's audio input (the feed from the Legislature mixer, a scrum, or
another official event) to MMI Live Events. MMI only records and transcribes it while an editor
has a live event running; the rest is discarded.

Use it only on a Mac that cannot run macOS 12 or later. macOS 12+ uses the standard
"MMI Live Ingest" package. These macOS versions no longer receive security updates from Apple:
replace the Mac when you can.

How it works
------------
Older macOS cannot connect to MMI securely with its own software, so the installer adds
MacPorts (an open-source package manager, included in this package) and installs from it:
  FFmpeg  encodes the audio
  sox     records the audio input
  curl    sends the audio to MMI (retrying if the connection drops) and checks the key
MacPorts downloads them from the internet; this can take from a few minutes to over an hour
on an old Mac.

What you need
-------------
- A Mac with OS X 10.7 (Lion) to macOS 11 (Big Sur).
- An administrator account (the installer asks for its password to install MacPorts).
- Apple's Command Line Tools:
  - OS X 10.7 and 10.8: download them with an Apple ID from
    https://developer.apple.com/download/all/ (search "Command Line Tools", choose the one for
    your OS X version, e.g. "Command Line Tools (OS X Lion) for Xcode - April 2013") and install.
  - OS X 10.9 and later: the installer asks macOS to install them for you.
- Internet access to the MacPorts servers (HTTP, HTTPS, and rsync on TCP port 873) and to the
  MMI server over HTTPS (port 443).
- The audio feed connected to the Mac's line or microphone input, or to a USB audio interface.
- An ingest key: an MMI administrator creates it in the MMI Editor, Content Configuration >
  Live Sources > add a source for this Mac. It is shown once; have it ready to paste.

Install
-------
1. Unzip the package (double-click the .zip).
2. Double-click "Install MMI Live Ingest (older macOS).command".
   If OS X says it cannot be opened because it is from an unidentified developer: right-click
   (or Control-click) the file, choose Open, then Open again.
3. Enter the administrator password when asked, and wait for MacPorts to install the software.
4. Answer the questions:
   - the MMI environment (Production unless told otherwise),
   - the ingest key (nothing is shown while you paste it; the installer checks it with MMI),
   - the audio input. The list can include output devices; the installer records five seconds
     to check the one you choose. "d" uses the input selected in System Preferences > Sound.
5. Choose whether to turn off sleep and start the Mac automatically after a power failure
   (recommended).

The capture then runs in the background, and starts again by itself after a crash or restart.

Set up the Mac
--------------
- System Preferences > Users & Groups: turn on automatic login for the user that runs the capture.
- macOS 10.14 and later: when macOS asks whether "MMI Live Ingest" may access the microphone,
  click OK. Check System Preferences > Security & Privacy > Privacy > Microphone: "MMI Live
  Ingest" must be ticked, or MMI receives silence.

Check, change or remove it
--------------------------
Double-click the installer again. It shows whether the capture is running and the end of its log,
and offers to change the configuration, update, restart, stop or uninstall.
The log is in ~/Library/Logs/MMI Live Ingest/live-ingest.log.

In the MMI Editor, the live source's "Last audio" time shows whether MMI is receiving the audio.

Problems
--------
- "MacPorts could not update": the network blocks rsync (TCP 873) to rsync.macports.org.
- "The server rejected the key": the key was replaced or the source disabled; get the current key.
- "Could not reach" the MMI address: check the network, proxy or firewall.
- The input is silent: check the cable, the mixer output level and the chosen input.
