# Capture output compatibility

AMF/NVENC/QSV use NV12 instead of forcing planar YUV420P; CPU x264 remains YUV420P. AAC is explicitly stereo at 48 kHz, FLV uses no_duration_filesize for non-seekable live sinks. The output preflight encodes synthetic BGR video and silence through the same output settings as live, including both orientations, into temporary FLV files. Capture-only errors retain bounded redacted details; publisher logs are still not exposed. The user's specific -22 cause and NVENC driver problem are not yet established. No encoder fallback or route changes are automatic.
