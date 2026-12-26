# Local globe geography

`earth-natural-earth.svg` is a styled equirectangular texture derived from
Natural Earth's 1:110m land polygons and land administrative boundary lines.
The Three.js globe projects it onto an actual sphere; site coordinates and
relationship arcs come exclusively from the component's inputs.

Source: [Natural Earth](https://www.naturalearthdata.com/), public domain under
its [terms of use](https://www.naturalearthdata.com/about/terms-of-use/).
The upstream revision, original source URLs and SHA-256 hashes are recorded in
`geography-provenance.json`. Coordinates were projected onto a 2048 × 1024 SVG
and rounded to 0.01 texture pixel. Colors and line styling are product-specific.
Boundaries are reference cartography and carry no claim about sovereignty.

All geography is bundled locally. There are no runtime tile services, paid
feeds, remote texture requests, or geography inferred from biotech evidence.
