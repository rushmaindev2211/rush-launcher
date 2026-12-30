// The Rush logo as vector art: an R made of rails. The lines run past the square, so
// wide layouts can show them up to the window's edge.
(() => {
    const RAILS = ["M300 1700V262H560a158 158 0 0 1 0 316H300", "M500 578L1400 1668"];

    // The tracks behind it, each with its colour. They grow in one after another.
    const TRACKS = [
        ["#bd74fb", "M-400 760H60L300 1000V1700"],
        ["#ffd23f", "M-400 120H120L420 420H760L1400 -220"],
        ["#8a4dff", "M760 -400V180L980 400V1700"],
        ["#ff7ac8", "M-400 420H40L200 580V1700"]
    ];

    // Each copy needs its own ids: a mask inside a hidden page stops working.
    let copies = 0;
    const svg = () => {
        const id = `rail${++copies}`;
        return `
<svg viewBox="0 0 998 992" aria-hidden="true" overflow="visible">
  <mask id="${id}" maskUnits="userSpaceOnUse" x="-400" y="-400" width="2000" height="2200">
    ${RAILS.map(d => `<path class="grow" style="--i:0" pathLength="1" stroke-linejoin="round" d="${d}"/>`).join("")}
    ${RAILS.map(d => `<path fill="none" stroke="#000" stroke-width="24" stroke-linejoin="round" d="${d}"/>`).join("")}
  </mask>
  ${TRACKS.map(([color, d], i) => `<path class="grow" style="--i:${i + 1};stroke:${color};stroke-width:22" stroke-linejoin="round" pathLength="1" d="${d}"/>`).join("")}
  <rect x="-400" y="-400" width="2000" height="2200" fill="#fff" mask="url(#${id})"/>
</svg>`;
    };

    customElements.define("rush-art", class extends HTMLElement {
        connectedCallback() { if (!this.firstElementChild) this.innerHTML = svg(); }

        // Lets the tracks grow again, e.g. when the game starts.
        fire() {
            this.innerHTML = svg();
        }
    });
})();
