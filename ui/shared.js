const $ = id => document.getElementById(id);

// --- Talking to the Windows side ---

const waiting = new Map();
const events = {}; // name -> what to do when Windows reports it
let nextId = 1;

function call(method, args = {}) {
    const id = nextId++;
    return new Promise((resolve, reject) => {
        waiting.set(id, { resolve, reject });
        chrome.webview.postMessage({ id, method, args });
    });
}

chrome.webview.addEventListener("message", ({ data }) => {
    if (data.event) return events[data.event]?.(data.data);

    const request = waiting.get(data.id);
    waiting.delete(data.id);
    if (data.error) request.reject(Object.assign(new Error(data.error.message), { code: data.error.code }));
    else request.resolve(data.result);
});

// --- Helpers ---

// Runs a button's action, keeps it from being pressed twice and shows any error.
async function act(button, action) {
    button.disabled = true;
    try {
        return await action();
    } catch (err) {
        handle(err);
    } finally {
        button.disabled = false;
    }
}

let toastTimer;
function toast(message) {
    $("toast").textContent = message;
    $("toast").hidePopover();
    $("toast").showPopover();
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => $("toast").hidePopover(), 3000 + message.length * 45);
}

// Builds an element; text always goes in as text, never as HTML.
function make(tag, props = {}, ...children) {
    const element = Object.assign(document.createElement(tag), props);
    element.append(...children);
    return element;
}

function empty(title, text, ...extra) {
    return make("div", { className: "empty" }, make("strong", {}, title), text, ...extra);
}
