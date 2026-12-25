# The posted-by comment

The Hypertherm Phoenix, Cincinnati CI Fiber, Cincinnati CL and Amada AMNC-F posts write one comment after the date
in each program's header, saying what posted it:

```
(OPENNEST 0.9.1 REV 12 EDITED BY PAT)
```

- `0.9.1`: the OpenNest version.
- `REV 12`: the nest's revision on the nest server. Left out when the nest is not on the server or
  was last saved to a file.
- `EDITED`: the nest changed after revision 12 was saved, so the program is not what revision 12
  holds. The marks posting leaves on the plates do not count; save before posting to leave it out.
- `BY PAT`: the Windows user who posted.

The nest's name is not repeated: it is each program's first comment. CNC Dispatch reads both and shows
them in its history, so keep the words and their order. User text cannot end the comment: `(` and `)`
become `[` and `]`, and anything that is not printable ASCII becomes `-`.

A post sees only the nest, so the desktop, console and MCP server hand it a `PostSource` through
`IPostProcessorSourceAware` before each post. A post handed none writes no line. The console posts files
and never names a revision. The MCP server also says `EDITED` when it could not read all of the
server's nest.

The comment changes nothing the machine does. The longest comment in the plasma programs on file is 35
characters; a long user name or a development version can make this one longer, so look at it on the
control the first time.
