# Math Renderer

`#settings {"mathRenderer": "mathml"}` switches equations from that line on to MathML, which the browser lays out.
This avoids overlapping exponents and equations split across PDF page breaks.

| Value | Behavior |
| --- | --- |
| `"html"` (default) | The classic CSS layout. |
| `"mathml"` | MathML laid out by the browser. |

The setting is per-document only, and one CalcpadCE file can switch back and forth.
`#UI` lines work in MathML too.
Their controls are ordinary HTML between the math parts, so the `.calcpad-ui-*` classes, `style`, and `reportStyle` described in [UI mode](ui-mode.md) keep working.
MathML uses different markup from the classic renderer, so equation CSS needs its own selectors, listed under [Custom CSS](#custom-css).
`#end settings` restores the previous renderer:

```calcpad
#settings {"mathRenderer": "mathml"}
a = 1/2
#end settings
b = 1/2
```

## Custom CSS

Put the CSS in `'<style>` lines inside a `#val` ... `#end val` block of the CalcpadCE file.
Do not use single quotes in the CSS, because a single quote ends the text; use double quotes instead.
The rules apply to the whole report.

```calcpad
#val
'<style>
'  .eq .var { color: darkorange; }
'  .eq mi.unit, .eq mo.unit { color: teal; }
'  .eq .m-matrix mtd { font-size: 120%; }
'</style>
#end val
#settings {"mathRenderer": "mathml"}
m = 2kg
M = [1; 2 | 3; 4]
```

One rule can style both renderers by listing both selectors.
The `.dark-theme` copies are there for the classic selector, which the dark theme would otherwise override:

```calcpad
#val
'<style>
'  .eq var, .eq .var, .dark-theme .eq var, .dark-theme .eq .var { color: darkorange; }
'</style>
#end val
a = 2
#settings {"mathRenderer": "mathml"}
b = 3
```

### Selectors

| To style | Classic | MathML |
| --- | --- | --- |
| Whole equation: color and size | `.eq` | `.eq` |
| Whole equation: font family | `.eq` | `.eq, .eq mi, .eq mn, .eq mtext, .eq mo:not([symmetric], .m-nary, .m-vec)` |
| Whole equation: weight and letter spacing | `.eq` | `.eq, .eq math` |
| Variables | `.eq var` | `.eq .var` |
| Vector and matrix names | `.eq b var` | `.eq .var.bold` |
| Function names | `.eq b` | `.eq .fn` |
| Units | `.eq i` | `.eq mi.unit, .eq mo.unit` |
| Unit exponents | `.eq sup.unit` | `.eq msup > mrow:has(> .unit) + mrow` |
| Numbers | None | `.eq mn` |
| Operators | `.eq em` (inline division only) | `.eq mo` (operators and brackets) |
| Subscripts | `.eq sub` | `.eq msub > :last-child` |
| Text of name subscripts | `.eq sub` | `.eq .sub` |
| Superscripts | `.eq sup` | `.eq msup > :last-child` |
| Sum, product, and integral limits | `.eq small` | `.eq munderover > :not(:first-child)` |
| Variables and units in limits | `.eq small var`, `.eq small i` | `.eq munderover > :not(:first-child) .var`, `.eq munderover > :not(:first-child) .unit` |
| Sum, product, and integral symbols | `.eq .nary` | `.eq .m-nary`, and `.eq .m-int` for integrals only |
| Root index | `.eq .nth` | `.eq mroot > :last-child` |
| Radical sign | `.eq .r, .eq .o0` | `.eq .m-surd` |
| Line over a root | `.eq .o0` | `.eq .m-radicand` (`border-top`) |
| Fraction line color | `.eq .dvl` | `.eq mfrac` |
| Fraction spacing: sides | `.eq .dvc` | `.eq mfrac` |
| Fraction spacing: above and below the line | `.eq .dvl` | `.eq mfrac > *` |
| Matrix cells | `.eq .matrix .td` | `.eq .m-matrix mtd` |
| Line between matrix rows, as in `[1; 2\|3; 4]` | `.eq .b0` | `.eq mo.m-divider` (`border-left`) |
| Vector and matrix brackets | `.eq .matrix .td:first-child`, `.eq .matrix .td:last-child` | `.eq mo.m-bracket` |
| Round brackets | `.eq .b0` to `.eq .b3` | `.eq mo.m-paren` |
| Absolute value bars | `.eq .b0` to `.eq .b3` | `.eq mo.m-bar` |
| All brackets, braces, and bars | None | `.eq mo[symmetric]` |
| Condition braces | `.eq .dvcs > :first-child` | `.eq mo.m-brace` |
| Condition rows | `.eq .dvs` | `.eq .m-cases mtd` |
| Vector arrows | `.eq .vec` | `.eq .m-vec` |
| Solver blocks | `.eq .block` | `.eq .m-block` |
| Keywords | `.eq .cond` | `.eq .cond` |
| Errors | `.eq .err` | `.eq .err` |
| Input fields and calculated inputs | `.eq input`, `.eq u` | `.eq input`, `.eq u` |
| Variables with a value tooltip, and the tooltip | `.eq .value`, `.eq .value:after` | `.eq .value`, `.eq .value:after` |

The color of a fraction line also applies to what is inside it, so set the contents back:

```calcpad
#val
'<style>
'  .eq mfrac, .eq .m-surd { color: crimson; }
'  .eq mfrac > * { color: black; }
'  .dark-theme .eq mfrac > * { color: #d4d4d4; }
'  .eq .m-radicand { border-top-color: crimson; }
'</style>
#end val
#settings {"mathRenderer": "mathml"}
c = sqrt(1/2 + 1/3)
```

Matrix brackets, absolute value bars, and the line over a root are borders, so their width and color can be changed:

```calcpad
#val
'<style>
'  .eq mo.m-bracket { border-color: crimson; }
'  .eq mo.m-bracket.m-left { border-left-width: 2pt; }
'  .eq mo.m-bracket.m-right { border-right-width: 2pt; }
'</style>
#end val
#settings {"mathRenderer": "mathml"}
M = [1; 2 | 3; 4]
```

### Dark theme

MathML selectors for variables, units, vector arrows, and sum symbols override both themes.
To use another color in the dark theme, add a rule that starts with `.dark-theme`, such as `.dark-theme .eq .var`.
The color of the whole equation and the colors of calculated inputs need the `.dark-theme` rule in both renderers.

### Limits

- `font-family` on `.eq` alone does not reach MathML text, so list `mi`, `mn`, `mtext`, and `mo` as in the table.
- Sum, product, and integral symbols, and vector arrows keep the math font with that selector.
- Alignment and spacing of condition and solver rows are set on the cells, so use `.eq .m-cases mtd` or `.eq .m-block mtd`, and set row spacing with `padding`.
- Use relative font sizes, such as `%` or `em`, because a size in `pt` stops text in exponents, subscripts, and limits from shrinking.
- Fraction lines are 1px thick, and CSS cannot change their thickness or style.
- Brackets and radical signs are drawn with CSS, so fonts do not affect them.
- Round brackets, braces, and radical signs can change color, but not line width or style.
- To move subscripts, superscripts, or vector arrows, use `position: relative` with `top`.
- Solver blocks have no `.arr` marker.
- The inline division slash cannot be selected apart from other operators.
