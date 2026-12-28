# Math Renderer

`#settings {"mathRenderer": "mathml"}` switches equations from that line on to MathML, which the browser lays out.
This avoids overlapping exponents and equations split across PDF page breaks.

| Value | Behavior |
| --- | --- |
| `"html"` (default) | The classic CSS layout. |
| `"mathml"` | MathML laid out by the browser. |

The setting is per-document only, and one file can switch back and forth.
`#end settings` restores the previous renderer:

```calcpad
#settings {"mathRenderer": "mathml"}
a = 1/2
#end settings
b = 1/2
```
