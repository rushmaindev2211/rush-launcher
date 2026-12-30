events.gameStopped = gameStopped;
events.problem = ({ message }) => toast(message);
events.crashed = ({ report }) => {
    $("crash-text").textContent = report;
    if (!$("crash").open) $("crash").showModal();
};
events.updating = ({ percent }) => {
    if (checking) return void ($("build-check").textContent = `Downloading, ${percent}%`);
    startingText = `Updating game, ${percent}%`;
    apply();
};
events.updatingLauncher = ({ percent }) => { $("update").textContent = percent < 100 ? `Updating, ${percent}%` : "Restarting..."; };

// --- State ---

let state = { signedIn: false, runningId: null, builds: [], settings: {} };
let me = null;
let view = "home";
let startingId = null;
let startingText = "Starting...";
let checking = false;

function apply(next) {
    if (next) state = next;

    $("signin").hidden = state.signedIn;
    $("app").hidden = !state.signedIn;
    if (!state.signedIn) return;

    renderLibrary();
    renderPlayButton();
    renderSettings();
    playTrailer();
}

function handle(err) {
    if (err.code == "signed_out" || err.code == "banned") return signedOut(err.message);
    if (err.code != "cancelled") toast(err.message);
}

// --- Sign in ---

function signinMessage(text, bad = false) {
    $("signin-message").textContent = text;
    $("signin-message").classList.toggle("bad", bad);
}

$("signin-button").onclick = async () => {
    signinMessage("Finish signing in with Discord in your browser, then come back here.");
    $("signin-button").disabled = true;
    $("signin-cancel").hidden = false;

    try {
        apply(await call("signIn"));
        await enter();
    } catch (err) {
        signinMessage(err.code == "cancelled" ? "Sign in with Discord to play." : err.message, err.code != "cancelled");
    } finally {
        $("signin-button").disabled = false;
        $("signin-cancel").hidden = true;
    }
};

$("signin-cancel").onclick = () => call("cancelSignIn");

async function signedOut(message) {
    me = null;
    apply(await call("signOut"));
    signinMessage(message || "Sign in with Discord to play.", Boolean(message));
}

async function enter() {
    signinMessage("Sign in with Discord to play.");
    show("home");
    await loadMe();
}

// A name with its tag, like [ Founder ], in front of it.
function withTag({ username, tag }) {
    if (!tag?.name) return [username];
    const badge = make("span", { className: "tag" }, `[ ${tag.name} ]`);
    badge.style.setProperty("--tag", tag.color);
    return [badge, ` ${username}`];
}

async function loadMe() {
    try {
        me = await call("get", { path: "me" });
    } catch (err) {
        return handle(err);
    }

    $("nav-avatar").src = $("account-avatar").src = me.avatar;
    $("account-name").replaceChildren(...withTag(me));
    $("home-name").replaceChildren(...withTag(me));

    const vbucks = `${me.vbucks.toLocaleString("en")} V-Bucks`;
    $("account-vbucks").textContent = vbucks;
    $("balance").textContent = vbucks;
}

// --- Pages ---

const loaders = { home: loadHome, compete: loadCompete, shop: loadShop, settings: loadMe, library: () => {} };

function show(name) {
    view = name;
    for (const page of document.querySelectorAll("[data-page]")) page.hidden = page.dataset.page != name;
    for (const button of document.querySelectorAll("nav button")) button.toggleAttribute("aria-current", button.dataset.view == name);

    loaders[name]();
    playTrailer();
}

for (const button of document.querySelectorAll("nav button")) button.onclick = () => show(button.dataset.view);

// --- Home ---

const trailer = $("trailer");
let trailerPaused = matchMedia("(prefers-reduced-motion: reduce)").matches;
let minimized = false;

// The trailer only runs while someone can see it, and never next to the game.
function playTrailer() {
    const wanted = !trailerPaused && !minimized && view == "home" && state?.signedIn && !state.runningId;
    if (wanted) trailer.play().catch(() => {}); // stopped again before it could start
    else trailer.pause();

    $("trailer-pause").classList.toggle("off", trailerPaused);
    $("trailer-pause").ariaLabel = $("trailer-pause").title = trailerPaused ? "Play trailer" : "Pause trailer";
    $("trailer-sound").classList.toggle("off", trailer.muted);
    $("trailer-sound").ariaLabel = $("trailer-sound").title = trailer.muted ? "Turn sound on" : "Turn sound off";
}

$("trailer-pause").onclick = () => { trailerPaused = !trailerPaused; playTrailer(); };
$("trailer-sound").onclick = () => { trailer.muted = !trailer.muted; playTrailer(); };
events.minimized = on => { minimized = on; playTrailer(); };

async function loadHome() {
    renderPlayButton();
    try {
        const status = await call("get", { path: "status" });
        offerUpdate(status.launcherVersion);
    } catch (err) {
        toast(err.message);
    }
}

// Compares versions like 1.10.0 and 1.9.2 part by part.
function isNewer(offered, current) {
    if (!offered) return false;
    return offered.split(".").slice(0, 3).join(".").localeCompare(current, "en", { numeric: true }) > 0;
}

// A newer launcher installs itself while no game runs or starts. When that fails, for example
// because the server is restarting, it's tried again at the next check. The button stays too.
const UPDATE_AGAIN = 4 * 60 * 1000; // a bit less than the time between two checks

let offeredVersion = null; // null until the server answered

function renderVersion() {
    const newer = isNewer(offeredVersion, state.version);
    const next = newer && offeredVersion.split(".").slice(0, 3).join(".");
    $("launcher-version").textContent = `Version ${state.version}` + (
        !offeredVersion ? "" :
        !newer ? ". This is the newest version." :
        state.runningId || startingId ? `. Version ${next} installs itself when you close the game.` :
        `. Version ${next} is ready.`);
}

function offerUpdate(offered) {
    const newer = isNewer(offered, state.version);
    offeredVersion = offered;
    renderVersion();
    $("update").hidden = !newer;
    if (!newer || state.runningId || startingId || $("update").disabled) return;

    const [version, time] = (localStorage.getItem("updateTried") || "").split(" ");
    const wait = Number(time) + UPDATE_AGAIN - Date.now();
    if (version == offered && wait > 0 && wait <= UPDATE_AGAIN) return;
    localStorage.setItem("updateTried", `${offered} ${Date.now()}`);
    $("update").click();
}

async function checkUpdate() {
    try {
        offerUpdate((await call("get", { path: "status" })).launcherVersion);
    } catch {
        // The server can't be reached: next time.
    }
}

// Also for players who aren't signed in, and never open Home.
setTimeout(checkUpdate, 10 * 1000);
setInterval(checkUpdate, 5 * 60 * 1000);

$("check-updates").onclick = event => act(event.currentTarget, async () => {
    localStorage.removeItem("updateTried"); // asked for by hand, so it doesn't wait
    offerUpdate((await call("get", { path: "status" })).launcherVersion);
});

// The launcher closes and opens again when this works.
$("update").onclick = event => act(event.currentTarget, async () => {
    $("update").textContent = "Updating...";
    try {
        await call("update");
    } catch (err) {
        $("update").textContent = "Update launcher";
        throw err;
    }
});

function lastBuild() {
    return [...state.builds].sort((a, b) => (b.lastPlayed || "").localeCompare(a.lastPlayed || ""))[0];
}

function renderPlayButton() {
    const button = $("home-play");
    const build = lastBuild();

    button.classList.toggle("stop", Boolean(state.runningId));
    button.classList.toggle("ready", Boolean(build) && !state.runningId && !startingId);

    if (state.runningId) {
        button.textContent = "Stop game";
        button.onclick = () => act(button, () => call("stop"));
    } else if (startingId) {
        button.textContent = startingText;
        button.onclick = null;
    } else if (build) {
        button.textContent = "Play";
        button.onclick = () => play(build);
    } else {
        button.textContent = "Add your build";
        button.onclick = () => { show("library"); addBuild(); };
    }
}

async function play(build) {
    if (startingId || state.runningId) return;
    startingId = build.id;
    startingText = "Starting...";
    apply();

    let next;
    try {
        next = await call("play", { id: build.id });
    } catch (err) {
        handle(err);
    }
    startingId = null;
    apply(next);
}

async function gameStopped() {
    apply(await call("state"));
    if (view == "home") loadHome();
    loadMe();
}

// --- Library ---

function renderLibrary() {
    if (state.builds.length == 0) {
        $("builds").replaceChildren(empty("No builds yet", "Press Add build and choose the folder that has \"FortniteGame\" and \"Engine\" inside."));
        return;
    }

    $("builds").replaceChildren(...state.builds.map(build => {
        const running = state.runningId == build.id;
        const starting = startingId == build.id;

        const cover = make("img", { className: "cover", alt: "", src: build.cover ? `https://covers.example/${build.cover}` : "img/logo-full.webp" });
        const main = make("button", { className: running ? "button stop" : "button play" }, running ? "Stop" : starting ? startingText : "Play");
        main.disabled = starting || (!running && Boolean(state.runningId || startingId));
        main.onclick = () => running ? act(main, () => call("stop")) : play(build);

        const options = make("button", { className: "button quiet", onclick: () => openOptions(build) }, "Options");

        return make("article", { className: "build" }, cover,
            make("div", { className: "info" },
                make("div", {},
                    make("strong", {}, `${build.name} (${build.version})`),
                    make("span", {}, running ? "Running" : starting ? "Starting" : build.lastPlayed ? `Played ${played(build.lastPlayed)}` : "Ready to play")),
                main, options));
    }));
}

function played(date) {
    const days = Math.round((new Date().setHours(0, 0, 0, 0) - new Date(date).setHours(0, 0, 0, 0)) / 86400000);
    return new Intl.RelativeTimeFormat("en", { numeric: "auto" }).format(-days, "day");
}

async function addBuild() {
    const label = $("add-build").lastChild;
    await act($("add-build"), async () => {
        label.textContent = "Checking build...";
        try {
            const before = state.builds.map(build => build.id);
            const next = await call("addBuild");
            if (next) {
                apply(next);
                const added = next.builds.find(build => !before.includes(build.id));
                const { broken } = await call("checkFiles", { id: added.id, sync: false });
                if (broken.length) showBroken(broken);
                else toast("Build added. Press Play to start.");
            }
        } finally {
            label.textContent = "Add build";
        }
    });
}

$("add-build").onclick = addBuild;

let editing = null;

function openOptions(build) {
    editing = build;
    $("build-name").value = build.name;
    $("build-path").textContent = build.folder;
    $("build-remove").disabled = state.runningId == build.id;
    $("options").showModal();
}

function buildAction(buttonId, method, done) {
    $(buttonId).onclick = event => act(event.currentTarget, async () => {
        const next = await call(method, { id: editing.id, name: $("build-name").value });
        if (next) apply(next);
        if (next && done) {
            $("options").close();
            toast(done);
        }
    });
}

buildAction("build-cover", "changeCover", "Cover changed.");
buildAction("build-folder", "openFolder");
buildAction("build-remove", "removeBuild", "Removed from the library. The game files are still on your PC.");

// Gets the Rush files that are missing, and names the game files that are.
$("build-check").onclick = event => act(event.currentTarget, async () => {
    const button = $("build-check"), label = button.textContent;
    button.textContent = "Checking...";
    checking = true;
    try {
        const { known, broken } = await call("checkFiles", { id: editing.id, sync: true });
        $("options").close();
        if (broken.length) showBroken(broken);
        else toast(known ? "All files are there. The Rush files are up to date." : "The Rush files are up to date. Rush can't check the game's own files for this version.");
    } finally {
        checking = false;
        button.textContent = label;
    }
});

const size = bytes => bytes >= 1e9 ? `${(bytes / 1e9).toFixed(1)} GB` : bytes >= 1e6 ? `${Math.round(bytes / 1e6)} MB` : `${Math.max(1, Math.round(bytes / 1e3))} KB`;

function showBroken(broken) {
    $("files-title").textContent = broken.length == 1 ? "1 Fortnite file has a problem" : `${broken.length} Fortnite files have a problem`;
    $("files-text").textContent = "Your copy of the game isn't complete, so it may crash or not start. Copy these files again from where you got the game. Rush only downloads its own files, not Fortnite's.";
    $("files-list").replaceChildren(...broken.map(file => make("li", {}, make("strong", {}, file.name),
        file.have < 0 ? "Missing" : `Not complete: ${size(file.have)} of ${size(file.size)}`)));
    $("files").showModal();
}

$("files-close").onclick = () => $("files").close();
$("crash-close").onclick = () => $("crash").close();
$("crash-copy").onclick = async () => {
    try {
        await navigator.clipboard.writeText($("crash-text").textContent);
        toast("Copied. Now paste it in your message.");
    } catch {
        getSelection().selectAllChildren($("crash-text"));
        toast("Press Ctrl+C to copy it.");
    }
};
$("options-cancel").onclick = () => $("options").close();

$("options").querySelector("form").onsubmit = event => {
    event.preventDefault();
    act($("options-save"), async () => {
        apply(await call("renameBuild", { id: editing.id, name: $("build-name").value }));
        $("options").close();
    });
};

// --- Compete ---

async function loadCompete() {
    try {
        const [status, board] = await Promise.all([call("get", { path: "status" }), call("get", { path: "leaderboard" })]);

        $("news").replaceChildren(...status.news.slice(0, 2).map(item =>
            make("article", {}, make("h3", {}, item.title), make("p", {}, item.body))));

        const when = date => new Date(date).toLocaleString("en", { dateStyle: "medium", timeStyle: "short" });
        const STATE = { soon: "Starts", live: "Live until", over: "Ended" };
        const events = status.tournaments.map(event => {
            const rules = [
                event.key && `Set the custom matchmaking key ${event.key} in Fortnite to play it.`,
                event.ends && `${event.pointsElimination} points for each elimination, ${event.pointsWin} for a win.`
            ].filter(Boolean).join(" ");
            const top = (event.top || []).map((player, i) => make("li", {},
                make("span", { className: "rank" }, String(i + 1)),
                make("strong", {}, ...withTag(player)),
                make("span", {}, player.points == 1 ? "1 point" : `${player.points} points`)));

            return make("div", { className: "event" },
                make("div", {}, make("strong", {}, event.title), make("p", {}, event.body || ""),
                    rules ? make("p", {}, rules) : "",
                    top.length ? make("ol", {}, ...top) : ""),
                make("time", {}, `${STATE[event.state] || ""} ${when(event.state == "live" || event.state == "over" ? event.ends || event.date : event.date)}`.trim()));
        });

        const players = board.players.map((player, i) => make("li", {},
            make("span", { className: "rank" }, String(i + 1)),
            make("img", { src: player.avatar, alt: "" }),
            make("strong", {}, ...withTag(player)),
            make("span", {}, player.wins == 1 ? "1 win" : `${player.wins} wins`)));

        $("compete").replaceChildren(
            make("h2", {}, "Tournaments"),
            ...(events.length ? events : [empty("No tournaments planned", "When the Rush team schedules one, it shows up here.")]),
            make("h2", {}, "Most wins"),
            players.length ? make("ol", {}, ...players) : empty("No wins yet", "Win a match to be the first name on the board."));
    } catch (err) {
        $("compete").replaceChildren(empty("Couldn't load this page", err.message));
    }
}

// --- Shop ---

async function loadShop() {
    loadMe();
    try {
        const [{ offers }, { packs }] = await Promise.all([call("get", { path: "shop" }), call("get", { path: "packs" })]);

        const section = (title, name) => {
            const items = offers.filter(offer => offer.section == name);
            if (items.length == 0) return [];

            return [make("h2", {}, title), make("div", { className: `offers ${name}` }, ...items.map(offer => {
                const card = make("article", { className: "offer" },
                    make("img", { className: "art", src: offer.image || "img/logo.png", alt: "" }),
                    make("div", {}, make("strong", {}, offer.name),
                        make("span", {}, offer.type, make("b", {}, offer.price ? offer.price.toLocaleString("en") : "Free"))));
                card.dataset.rarity = offer.rarity;
                return card;
            }))];
        };

        const content = [...section("Featured", "featured"), ...section("Daily", "daily")];
        if (packs.length) content.unshift(make("h2", {}, "Packs"), make("div", { className: "packs" }, ...packs.map(packCard)));
        $("shop").replaceChildren(...(content.length ? content : [empty("The shop is empty", "New items show up here when the Rush team adds them.")]));
    } catch (err) {
        $("shop").replaceChildren(empty("Couldn't load the shop", err.message));
    }
}

const priceText = price => price ? `${price.toLocaleString("en")} V-Bucks` : "Free";
const countText = ({ owned, items }) => owned == items.length ? "You have everything in it" : owned ? `You have ${owned} of ${items.length}` : items.length == 1 ? "1 item" : `${items.length} items`;

function packCard(pack) {
    const pictures = pack.items.filter(item => item.image).slice(0, 4).map(item => make("img", { src: item.image, alt: "", loading: "lazy" }));
    const card = make("button", { className: "pack", onclick: () => openPack(pack) },
        make("span", { className: "pack-art" }, ...pictures),
        make("strong", {}, pack.name),
        make("span", { className: "pack-price" }, countText(pack), make("b", {}, priceText(pack.price))));
    card.style.setProperty("--pack", pack.color);
    return card;
}

function openPack(pack) {
    const all = pack.owned == pack.items.length;
    $("pack").style.setProperty("--pack", pack.color);
    $("pack-title").textContent = pack.name;
    $("pack-text").textContent = [pack.text, `${countText(pack)}.`].filter(Boolean).join(" ");
    $("pack-items").replaceChildren(...pack.items.map(item => {
        const card = make("figure", {}, make("img", { src: item.image || "img/mark.svg", alt: "", loading: "lazy" }), make("figcaption", { title: item.name }, item.name));
        card.dataset.rarity = item.rarity;
        return card;
    }));

    $("pack-buy").textContent = all ? "You have it" : pack.price ? `Buy for ${priceText(pack.price)}` : "Get it free";
    $("pack-buy").disabled = all;
    $("pack-buy").onclick = event => act(event.currentTarget, async () => {
        const { given } = await call("buyPack", { id: pack.id });
        $("pack").close();
        toast(`${pack.name} is yours: ${given == 1 ? "1 new item is" : `${given} new items are`} in your locker.`);
        loadShop();
    });

    $("pack-to").value = "";
    $("pack-send").textContent = pack.price ? `Gift for ${priceText(pack.price)}` : "Send as a gift";
    $("pack-gift").onsubmit = event => {
        event.preventDefault();
        act($("pack-send"), async () => {
            const { to } = await call("giftPack", { id: pack.id, to: $("pack-to").value.trim() });
            $("pack").close();
            toast(`You gave ${pack.name} to ${to}.`);
            loadShop();
        });
    };
    $("pack").showModal();
}

$("pack-close").onclick = () => $("pack").close();

// --- Settings ---

function renderSettings() {
    $("arguments").value = state.settings.launchArguments;
    $("discord-status").checked = state.settings.discordStatus;
    showGameOptions();
    renderVersion();
}

// Each switch under "In the game", and its name in the settings.
const gameOptions = { "potato-graphics": "potatoGraphics", "bubble-builds": "bubbleBuilds" };

function showGameOptions() {
    for (const [id, name] of Object.entries(gameOptions)) $(id).checked = state.settings[name];
}

// Also changed from inside the game.
events.optionsChanged = options => {
    Object.assign(state.settings, options);
    showGameOptions();
};

for (const [id, name] of Object.entries(gameOptions))
    $(id).onchange = event => act(event.currentTarget, () => call(name, { on: $(id).checked }));

$("settings-form").onsubmit = event => {
    event.preventDefault();
    act(event.submitter, async () => {
        apply(await call("saveSettings", { server: state.settings.server, launchArguments: $("arguments").value, discordStatus: $("discord-status").checked }));
        if (state.signedIn) toast("Settings saved.");
        else signinMessage("You switched servers. Sign in again to continue.");
    });
};

$("open-account").onclick = () => call("openAccount").catch(handle);
$("sign-out").onclick = event => act(event.currentTarget, () => signedOut());

// --- Start ---

$("minimize").onclick = () => call("minimize");
$("close").onclick = () => call("close");

call("state").then(next => {
    apply(next);
    if (next.signedIn) enter();
});
