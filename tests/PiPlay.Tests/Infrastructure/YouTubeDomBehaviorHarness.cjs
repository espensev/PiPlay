"use strict";

const fs = require("node:fs");
const vm = require("node:vm");

const input = JSON.parse(fs.readFileSync(0, "utf8"));
const failures = [];
let passed = 0;

function assert(condition, message) {
  if (!condition) throw new Error(message);
}

function equal(actual, expected, message) {
  if (!Object.is(actual, expected)) {
    throw new Error(`${message} (expected ${JSON.stringify(expected)}, got ${JSON.stringify(actual)})`);
  }
}

function scenario(name, action) {
  try {
    action();
    passed++;
    process.stdout.write(`PASS ${name}\n`);
  } catch (error) {
    failures.push(`${name}: ${error && error.stack ? error.stack : error}`);
    process.stderr.write(`FAIL ${name}\n`);
  }
}

class EventHub {
  constructor() {
    this.listeners = new Map();
  }

  addEventListener(type, listener) {
    const listeners = this.listeners.get(type) || [];
    listeners.push(listener);
    this.listeners.set(type, listeners);
  }

  removeEventListener(type, listener) {
    const listeners = this.listeners.get(type) || [];
    this.listeners.set(type, listeners.filter(candidate => candidate !== listener));
  }

  emit(type, event = {}) {
    event.type = type;
    event.currentTarget = this;
    for (const listener of [...(this.listeners.get(type) || [])]) listener.call(this, event);
    return event;
  }

  listenerCount(type) {
    return (this.listeners.get(type) || []).length;
  }
}

class FakeStyle {
  constructor() {
    this.values = new Map();
  }

  getPropertyValue(name) {
    return this.values.get(name) || "";
  }

  setProperty(name, value) {
    this.values.set(name, String(value));
  }
}

class FakeClassList {
  constructor(owner, initial = []) {
    this.owner = owner;
    this.values = new Set(initial);
    this.sync();
  }

  reset(value) {
    this.values = new Set(String(value || "").split(/\s+/).filter(Boolean));
    this.sync();
  }

  sync() {
    this.owner._className = [...this.values].join(" ");
  }

  contains(name) {
    return this.values.has(name);
  }

  add(...names) {
    for (const name of names) this.values.add(name);
    this.sync();
  }

  remove(...names) {
    for (const name of names) this.values.delete(name);
    this.sync();
  }

  toggle(name, force) {
    const enabled = force === undefined ? !this.values.has(name) : !!force;
    if (enabled) this.values.add(name);
    else this.values.delete(name);
    this.sync();
    return enabled;
  }
}

function dataPropertyName(attributeName) {
  return attributeName.slice(5).replace(/-([a-z])/g, (_, letter) => letter.toUpperCase());
}

function refuseHtmlString(sink) {
  throw new TypeError(`Failed to set the '${sink}' property on 'Element': ` +
    "This document requires 'TrustedHTML' assignment.");
}

const HTML_NAMESPACE = "http://www.w3.org/1999/xhtml";
const SVG_NAMESPACE = "http://www.w3.org/2000/svg";

class FakeElement extends EventHub {
  constructor(tagName = "div", options = {}) {
    super();
    this.nodeType = 1;
    this.tagName = String(tagName).toUpperCase();
    this.namespaceURI = options.namespaceURI || HTML_NAMESPACE;
    this.id = options.id || "";
    this._className = "";
    this.classList = new FakeClassList(this, options.classes || []);
    this.attributes = new Map();
    this.dataset = {};
    this.style = new FakeStyle();
    this.children = [];
    this.parentNode = null;
    this.hidden = false;
    this.disabled = false;
    this.title = "";
    this.value = options.value === undefined ? "" : String(options.value);
    this.textContent = options.textContent || "";
    this._connected = false;
    this.clickCount = 0;
    this.blurCount = 0;
    this.active = false;
    this.focusVisible = false;
    this.hovered = false;
    this.pointerCaptureId = null;

    for (const [name, value] of Object.entries(options.attributes || {})) {
      this.setAttribute(name, value);
    }
  }

  get className() {
    return this._className;
  }

  set className(value) {
    this.classList.reset(value);
  }

  // YouTube serves "Content-Security-Policy: require-trusted-types-for 'script'", so the browser
  // refuses HTML strings here. A fake that accepted them kept this suite green while every real
  // Focused Popout lost its overlay.
  set innerHTML(value) { refuseHtmlString("innerHTML"); }

  set outerHTML(value) { refuseHtmlString("outerHTML"); }

  get isConnected() {
    return this._connected;
  }

  connect() {
    this._connected = true;
    for (const child of this.children) child.connect();
  }

  disconnect() {
    this._connected = false;
    for (const child of this.children) child.disconnect();
  }

  appendChild(child) {
    child.parentNode = this;
    this.children.push(child);
    if (this.isConnected) child.connect();
    return child;
  }

  replaceChildren(...children) {
    for (const child of this.children) {
      child.parentNode = null;
      child.disconnect();
    }
    this.children = [];
    for (const child of children) this.appendChild(child);
  }

  remove() {
    if (!this.parentNode) return;
    this.parentNode.children = this.parentNode.children.filter(child => child !== this);
    this.parentNode = null;
    this.disconnect();
  }

  contains(candidate) {
    if (candidate === this) return true;
    return this.children.some(child => child.contains(candidate));
  }

  setAttribute(name, value) {
    const text = String(value);
    this.attributes.set(name, text);
    if (name === "id") this.id = text;
    else if (name === "class") this.className = text;
    else if (name === "title") this.title = text;
    else if (name === "value") this.value = text;
    else if (name.startsWith("data-")) this.dataset[dataPropertyName(name)] = text;
  }

  getAttribute(name) {
    if (name === "id") return this.id || null;
    if (name === "class") return this.className || null;
    return this.attributes.has(name) ? this.attributes.get(name) : null;
  }

  matches(selectorList) {
    return String(selectorList).split(",").some(selector => this.matchesOne(selector.trim()));
  }

  matchesOne(selector) {
    if (!selector) return false;
    if (selector === ":active") return !!this.active;
    if (selector === ":focus-visible") return !!this.focusVisible;
    const nested = selector.match(/^(.+) (\S+)$/);
    if (nested) {
      if (!this.matchesOne(nested[2])) return false;
      for (let up = this.parentNode; up; up = up.parentNode) {
        if (up.matchesOne(nested[1])) return true;
      }
      return false;
    }
    if (selector.endsWith(":hover")) {
      return !!this.hovered && this.matchesOne(selector.slice(0, -6));
    }

    const notAttribute = selector.match(/^(.*):not\(\[([^=]+)=['"]([^'"]+)['"]\]\)$/);
    if (notAttribute) {
      return this.matchesOne(notAttribute[1]) && this.getAttribute(notAttribute[2]) !== notAttribute[3];
    }

    const attribute = selector.match(/^\[([^=\]]+)(?:=['"]?([^'"\]]+)['"]?)?\]$/);
    if (attribute) {
      const current = this.getAttribute(attribute[1]);
      return attribute[2] === undefined ? current !== null : current === attribute[2];
    }

    if (selector.startsWith("#")) return this.id === selector.slice(1);
    if (selector.startsWith(".")) return this.classList.contains(selector.slice(1));

    const tagAndClass = selector.match(/^([a-z0-9-]+)\.([a-z0-9_-]+)$/i);
    if (tagAndClass) {
      return this.tagName === tagAndClass[1].toUpperCase() && this.classList.contains(tagAndClass[2]);
    }

    return /^[a-z0-9-]+$/i.test(selector) && this.tagName === selector.toUpperCase();
  }

  closest(selectorList) {
    for (let current = this; current; current = current.parentNode) {
      if (current.matches(selectorList)) return current;
    }
    return null;
  }

  querySelector(selector) {
    return querySelectorWithin(this, selector);
  }

  hasPointerCapture(pointerId) {
    return this.pointerCaptureId === pointerId;
  }

  releasePointerCapture(pointerId) {
    if (this.pointerCaptureId === pointerId) this.pointerCaptureId = null;
  }

  click() {
    this.clickCount++;
  }

  blur() {
    this.blurCount++;
    this.focusVisible = false;
  }
}

class FakeMediaElement extends FakeElement {
  constructor() {
    super("video", { classes: ["html5-main-video"] });
    this.paused = true;
    this.duration = 120;
    this.readyState = 4;
    this.played = { length: 1 };
    this.writes = [];
    this.seekable = { length: 1, start: () => 0, end: () => this.duration };
    this.playCount = 0;
    this.pauseCount = 0;
    for (const [name, initial] of Object.entries({ muted: false, volume: 1, playbackRate: 1, currentTime: 12 })) {
      let value = initial;
      Object.defineProperty(this, name, {
        get: () => value,
        set: next => { this.writes.push(name); value = next; },
        configurable: true,
      });
    }
  }

  // What YouTube itself does; the overlay only listens.
  play() {
    this.playCount++;
    this.paused = false;
    this.emit("play", { isTrusted: true, target: this });
    return { catch() {} };
  }

  pause() {
    this.pauseCount++;
    this.paused = true;
    this.emit("pause", { isTrusted: true, target: this });
  }
}

function descendants(root) {
  const result = [];
  for (const child of root.children) {
    result.push(child, ...descendants(child));
  }
  return result;
}

function querySelectorWithin(root, selectorList) {
  const selectors = String(selectorList).split(",").map(selector => selector.trim());
  for (const element of descendants(root)) {
    if (selectors.some(selector => element.matchesOne(selector))) return element;
  }
  return null;
}

class FakeDocument extends EventHub {
  constructor({ includePlayer = true, adClass = null } = {}) {
    super();
    this.readyState = "complete";
    this.activeElement = null;
    this.pageFocused = true;
    this.fullscreenElement = null;
    this.pointerLockElement = null;
    this.title = "";
    this.documentElement = new FakeElement("html");
    this.head = new FakeElement("head");
    this.body = new FakeElement("body");
    this.documentElement.appendChild(this.head);
    this.documentElement.appendChild(this.body);
    this.documentElement.connect();

    this.player = null;
    this.media = null;
    this.nativeCaptions = null;
    this.nativeNext = null;
    this.nativePlay = null;
    this.nativeAdControl = null;

    if (includePlayer) {
      this.player = new FakeElement("div", { id: "movie_player", classes: ["html5-video-player"] });
      if (adClass) this.player.classList.add(adClass);
      this.media = new FakeMediaElement();
      this.nativeCaptions = new FakeElement("button", { classes: ["ytp-subtitles-button"] });
      this.nativeCaptions.setAttribute("aria-pressed", "false");
      this.nativeNext = new FakeElement("button", { classes: ["ytp-next-button"] });
      this.nativeNext.setAttribute("aria-disabled", "false");
      this.nativePlay = new FakeElement("button", { classes: ["ytp-play-button"] });
      this.player.appendChild(this.media);
      this.player.appendChild(this.nativeCaptions);
      this.player.appendChild(this.nativeNext);
      this.nativeAdControl = new FakeElement("button", { classes: ["ytp-ad-skip-button"] });
      this.player.appendChild(this.nativePlay);
      this.player.appendChild(this.nativeAdControl);
      this.body.appendChild(this.player);
    }
  }

  get focused() {
    const root = this.getElementById("piplay-focused-overlay");
    if (!root) return null;
    const controls = {};
    for (const element of descendants(root)) {
      const action = element.getAttribute("data-action");
      if (action) controls[action] = element;
    }
    return { root, controls, title: root.querySelector(".piplay-focused-title") };
  }

  hasFocus() {
    return this.pageFocused;
  }

  createElement(tagName) {
    return new FakeElement(tagName);
  }

  createElementNS(namespaceURI, tagName) {
    return new FakeElement(tagName, { namespaceURI });
  }

  getElementById(id) {
    if (this.documentElement.id === id) return this.documentElement;
    return descendants(this.documentElement).find(element => element.id === id) || null;
  }

  contains(element) {
    return this.documentElement.contains(element);
  }

  querySelector(selector) {
    if (selector === "#movie_player,.html5-video-player") return this.player;
    if (selector === "#movie_player video.html5-main-video,video.html5-main-video,video") return this.media;
    return querySelectorWithin(this.documentElement, selector);
  }
}

// One list per environment, so a scenario can stand in for the browser noticing a change.
function observerClass(observers) {
  return class {
    constructor(callback) {
      this.callback = callback;
      this.target = null;
      this.options = null;
      observers.push(this);
    }

    observe(target, options) {
      this.target = target;
      this.options = options;
    }

    disconnect() {
      this.target = null;
    }
  };
}

function createEnvironment(options = {}) {
  const document = new FakeDocument(options);
  const window = new EventHub();
  const messages = [];
  let timerId = 0;
  const timers = new Map();
  const time = { now: 1000 };

  window.top = options.topLevel === false ? {} : window;
  window.document = document;
  window.location = {
    hostname: options.hostname || "www.youtube.com",
    pathname: options.pathname || "/watch",
  };
  window.chrome = {
    webview: {
      postMessage(message) {
        messages.push(String(message));
      },
    },
  };
  window.setTimeout = (callback, delay) => {
    const id = ++timerId;
    timers.set(id, { callback, delay, interval: false });
    return id;
  };
  window.clearTimeout = id => timers.delete(id);
  window.setInterval = (callback, delay) => {
    const id = ++timerId;
    timers.set(id, { callback, delay, interval: true });
    return id;
  };
  window.clearInterval = id => timers.delete(id);
  window.dispatchEvent = event => window.emit(event.type, event);

  const observers = [];
  const sandbox = {
    window,
    document,
    location: window.location,
    Node: { ELEMENT_NODE: 1 },
    MutationObserver: observerClass(observers),
    Event: class { constructor(type) { this.type = type; } },
    performance: { now: () => time.now },
    URL,
    console,
  };
  const context = vm.createContext(sandbox);
  return { context, window, document, messages, timers, observers, time };
}

function execute(environment, script) {
  return vm.runInContext(script, environment.context, { timeout: 1000 });
}

function pointerEvent(target, player, overrides = {}) {
  const event = {
    isTrusted: true,
    isPrimary: true,
    button: 0,
    buttons: 1,
    pointerType: "mouse",
    pointerId: 7,
    clientX: 0,
    clientY: 0,
    target,
    defaultPrevented: false,
    immediatePropagationStopped: false,
    composedPath: () => player ? [target, player] : [target],
    preventDefault() { this.defaultPrevented = true; },
    stopImmediatePropagation() { this.immediatePropagationStopped = true; },
  };
  return Object.assign(event, overrides);
}

function actionEvent(target, trusted) {
  return {
    isTrusted: trusted,
    target,
    defaultPrevented: false,
    preventDefault() { this.defaultPrevented = true; },
    stopImmediatePropagation() {},
  };
}

function runNextTimeout(environment) {
  const entry = [...environment.timers.entries()].find(([, timer]) => !timer.interval);
  assert(entry, "expected a scheduled timeout");
  const [id, timer] = entry;
  environment.timers.delete(id);
  timer.callback();
  return timer.delay;
}

function authorizePassive(environment) {
  equal(execute(environment, input.passiveAuthorizeScript), true,
    "passive document authorization script must return true");
}

function authorizeFocused(environment) {
  equal(execute(environment, input.focusedAuthorizeScript), true,
    "Focused document authorization script must return true");
  equal(execute(environment, input.focusedStateRequestScript), true,
    "Focused state request script must return true");
}

// What the window sends for the Standard view, and after a Focused view that did not open.
function withdrawFocused(environment) {
  equal(execute(environment, input.focusedWithdrawScript), true, "the withdrawal must say that the page is free of it");
}

scenario("passive drag preserves clicks until one trusted threshold crossing", () => {
  const revoked = createEnvironment();
  execute(revoked, input.passiveScript);
  const revokedDown = pointerEvent(revoked.document.media, revoked.document.player);
  const revokedMove = pointerEvent(revoked.document.media, revoked.document.player, { clientX: 10 });
  revoked.window.emit("pointerdown", revokedDown);
  revoked.window.emit("pointermove", revokedMove);
  equal(revoked.messages.length, 0, "revoked passive script must not post");

  const environment = createEnvironment();
  execute(environment, input.passiveScript);
  authorizePassive(environment);
  const target = environment.document.media;
  target.pointerCaptureId = 7;

  const down = pointerEvent(target, environment.document.player);
  const below = pointerEvent(target, environment.document.player, { clientX: 3, clientY: 3 });
  environment.window.emit("pointerdown", down);
  environment.window.emit("pointermove", below);
  equal(environment.messages.length, 0, "below-threshold movement must not post");
  equal(below.defaultPrevented, false, "below-threshold movement must remain untouched");
  environment.window.emit("pointerup", pointerEvent(target, environment.document.player));
  const ordinaryClick = actionEvent(target, true);
  environment.window.emit("click", ordinaryClick);
  equal(ordinaryClick.defaultPrevented, false, "ordinary click must not be suppressed");

  const crossing = pointerEvent(target, environment.document.player, { clientX: 4 });
  environment.window.emit("pointerdown", pointerEvent(target, environment.document.player));
  environment.window.emit("pointermove", crossing);
  environment.window.emit("pointermove", pointerEvent(target, environment.document.player, { clientX: 20 }));
  equal(environment.messages.length, 1, "threshold gesture must post exactly once");
  assert(crossing.defaultPrevented && crossing.immediatePropagationStopped,
    "threshold-crossing move must be suppressed before native handoff");
  equal(target.pointerCaptureId, null, "pointer capture must be released before native handoff");

  const message = JSON.parse(environment.messages[0]);
  equal(message.channel, "piplay.window", "drag channel");
  equal(message.type, "dragStart", "drag message type");
  equal(message.nonce, input.nonce, "drag nonce");
  equal(message.documentToken, input.documentToken, "drag document token");
  assert(!Object.hasOwn(message, "clientX") && !Object.hasOwn(message, "clientY"),
    "drag payload must not expose pointer coordinates");

  const suppressedClick = actionEvent(target, true);
  environment.window.emit("click", suppressedClick);
  equal(suppressedClick.defaultPrevented, true, "only the completed drag click must be suppressed");
  const followingClick = actionEvent(target, true);
  environment.window.emit("click", followingClick);
  equal(followingClick.defaultPrevented, false, "click suppression must clear after one click");
});

scenario("passive drag rejects synthetic, touch, non-primary, child-frame, and non-player gestures", () => {
  const environment = createEnvironment();
  execute(environment, input.passiveScript);
  authorizePassive(environment);
  const target = environment.document.media;
  const player = environment.document.player;

  const rejectedDowns = [
    { isTrusted: false },
    { pointerType: "touch" },
    { isPrimary: false },
    { button: 1 },
  ];
  for (const override of rejectedDowns) {
    environment.window.emit("pointerdown", pointerEvent(target, player, override));
    environment.window.emit("pointermove", pointerEvent(target, player, { clientX: 20 }));
    environment.window.emit("pointerup", pointerEvent(target, player));
  }

  environment.window.emit("pointerdown", pointerEvent(target, player));
  environment.window.emit("pointermove", pointerEvent(target, player, { isTrusted: false, clientX: 20 }));
  environment.window.emit("pointerup", pointerEvent(target, player));

  const outside = new FakeElement("div");
  environment.document.body.appendChild(outside);
  environment.window.emit("pointerdown", pointerEvent(outside, null));
  environment.window.emit("pointermove", pointerEvent(outside, null, { clientX: 20 }));
  equal(environment.messages.length, 0, "rejected passive gestures must not post");

  const child = createEnvironment({ topLevel: false });
  execute(child, input.passiveScript);
  equal(child.window.listenerCount("pointerdown"), 0, "child frame must not install drag listeners");
  equal(child.window.__piplaySurfaceDrag, undefined, "child frame must not get the drag handle");
});

scenario("passive drag excludes every declared interactive YouTube and PiPlay surface", () => {
  const environment = createEnvironment();
  execute(environment, input.passiveScript);
  authorizePassive(environment);
  const player = environment.document.player;
  const excludedTargets = [
    new FakeElement("a"),
    new FakeElement("button"),
    new FakeElement("input"),
    new FakeElement("select"),
    new FakeElement("textarea"),
    new FakeElement("div", { attributes: { role: "button" } }),
    new FakeElement("div", { attributes: { role: "slider" } }),
    new FakeElement("div", { attributes: { role: "menuitem" } }),
    new FakeElement("div", { attributes: { contenteditable: "true" } }),
    new FakeElement("div", { attributes: { "data-piplay-no-drag": "true" } }),
    ...[
      "piplay-focused-overlay", "ytp-progress-bar-container", "ytp-volume-area",
      "ytp-subtitles-button", "ytp-settings-button", "ytp-fullscreen-button",
      "ytp-popup", "ytp-settings-menu", "ytp-menuitem", "ytp-ce-element",
      "ytp-endscreen-content", "ytp-cards-button", "ytp-cards-teaser",
      "ytp-caption-window-container", "ytp-ad-overlay-container", "ytp-ad-player-overlay",
    ].map(className => new FakeElement("div", { classes: [className] })),
  ];

  for (const target of excludedTargets) {
    player.appendChild(target);
    environment.window.emit("pointerdown", pointerEvent(target, player));
    environment.window.emit("pointermove", pointerEvent(target, player, { clientX: 20 }));
    environment.window.emit("pointerup", pointerEvent(target, player));
  }
  equal(environment.messages.length, 0, "interactive targets must never arm passive dragging");

  for (const className of ["ytp-chrome-bottom", "ytp-chrome-top"]) {
    const blankChrome = new FakeElement("div", { classes: [className] });
    player.appendChild(blankChrome);
    environment.window.emit("pointerdown", pointerEvent(blankChrome, player));
    environment.window.emit("pointermove", pointerEvent(blankChrome, player, { clientX: 20 }));
    environment.window.emit("pointerup", pointerEvent(blankChrome, player));
  }
  equal(environment.messages.length, 2, "blank YouTube chrome containers must remain draggable");
  equal(JSON.parse(environment.messages[0]).type, "dragStart", "bottom chrome drag message type");
  equal(JSON.parse(environment.messages[1]).type, "dragStart", "top chrome drag message type");
});

scenario("passive drag document-token rotation clears an armed stale gesture", () => {
  const environment = createEnvironment();
  execute(environment, input.passiveScript);
  authorizePassive(environment);
  const target = environment.document.media;
  const player = environment.document.player;

  environment.window.emit("pointerdown", pointerEvent(target, player));
  equal(execute(environment, input.passiveReauthorizeScript), true,
    "replacement passive authorization must return true");
  environment.window.emit("pointermove", pointerEvent(target, player, { clientX: 20 }));
  equal(environment.messages.length, 0, "token rotation must clear an armed old-document gesture");

  environment.window.emit("pointerdown", pointerEvent(target, player));
  environment.window.emit("pointermove", pointerEvent(target, player, { clientX: 20 }));
  equal(environment.messages.length, 1, "new document gesture must post");
  equal(JSON.parse(environment.messages[0]).documentToken, input.replacementDocumentToken,
    "new document gesture must carry only the replacement token");
});

const WINDOW_ACTIONS = ["saveProfile", "settings", "togglePresentation", "pinToggle", "fullscreenToggle", "close"];

function focusedEnvironment(options) {
  const environment = createEnvironment(options);
  execute(environment, input.focusedScript);
  authorizeFocused(environment);
  environment.messages.length = 0;
  return environment;
}

// YouTube renames the document; the browser then tells whoever watches <head>.
function renameDocument(environment, title) {
  environment.document.title = title;
  const watching = environment.observers.filter(observer => observer.target === environment.document.head);
  equal(watching.length, 1, "exactly one observer must watch the head for title changes");
  assert(watching[0].options.childList && watching[0].options.subtree && watching[0].options.characterData,
    "the title observer must see a replaced title element and an edited title text");
  watching[0].callback([]);
}

function assertPlaybackUntouched(environment, when) {
  const media = environment.document.media;
  equal(media.writes.join(","), "", `${when}: the overlay must never write to the video`);
  equal(media.playCount, 0, `${when}: the overlay must never play`);
  equal(media.pauseCount, 0, `${when}: the overlay must never pause`);
  for (const native of ["nativePlay", "nativeNext", "nativeCaptions"]) {
    equal(environment.document[native].clickCount, 0, `${when}: the overlay must never click ${native}`);
  }
}

scenario("Focused surface offers exactly the six window actions and no playback control", () => {
  for (const adClass of [null, "ad-showing", "ad-interrupting"]) {
    const environment = focusedEnvironment({ adClass });
    const { root } = environment.document.focused;
    const elements = descendants(root);
    equal(elements.map(element => element.getAttribute("data-action")).filter(Boolean).join(","),
      WINDOW_ACTIONS.join(","), "plate actions, in order");
    equal(elements.filter(element => element.tagName === "BUTTON").length, 6, "button count");
    equal(elements.filter(element => ["INPUT", "SELECT", "VIDEO"].includes(element.tagName)).length, 0,
      "no sliders or inputs");
    for (const action of WINDOW_ACTIONS) {
      const button = environment.document.focused.controls[action];
      root.emit("click", actionEvent(button, true));
    }
    equal(environment.messages.map(message => JSON.parse(message).action).join(","), WINDOW_ACTIONS.join(","),
      "each trusted button posts its own action, ad or not");
    assertPlaybackUntouched(environment, `after every button (${adClass || "no ad"})`);
    const skip = environment.document.nativeAdControl;
    assert(skip.isConnected && !skip.hidden, `${adClass} must leave native ad controls connected and visible`);
    equal(skip.clickCount, 0, "the overlay must never click Skip");
    const css = environment.document.getElementById("piplay-focused-surface-style").textContent;
    assert(!/ytp-(ad|skip)/.test(css), "the overlay style must not restyle or hide YouTube's ad controls");
    assert(/\.piplay-focused-overlay \{[^}]*pointer-events: none/.test(css),
      "the full-page overlay layer must not take the pointer from what is under it");
  }
});

scenario("Focused surface rejects synthetic clicks and keeps the closed request schema", () => {
  const environment = focusedEnvironment();
  const { root, controls } = environment.document.focused;
  for (const action of WINDOW_ACTIONS) root.emit("click", actionEvent(controls[action], false));
  equal(environment.messages.length, 0, "synthetic clicks must not post native actions");

  root.emit("click", actionEvent(controls.close, true));
  equal(environment.messages.length, 1, "trusted Close must post exactly one native request");
  const message = JSON.parse(environment.messages[0]);
  equal(message.channel, "piplay.focused", "Focused native channel");
  equal(message.type, "request", "Focused native message type");
  equal(message.action, "close", "Focused native action");
  equal(message.nonce, input.nonce, "Focused native nonce");
  equal(message.documentToken, input.documentToken, "Focused native document token");
  equal(Object.keys(message).sort().join(","), "action,channel,documentToken,nonce,type,v",
    "Focused request must retain its exact closed schema");
});

function keyEvent(key) {
  return {
    isTrusted: true,
    key,
    propagationStopped: false,
    defaultPrevented: false,
    stopPropagation() { this.propagationStopped = true; },
    stopImmediatePropagation() { this.propagationStopped = true; },
    preventDefault() { this.defaultPrevented = true; },
  };
}

scenario("Focused buttons keep Space and Enter from YouTube and leave every other key to it", () => {
  const environment = focusedEnvironment();
  const { root } = environment.document.focused;
  for (const type of ["keydown", "keyup"]) {
    for (const key of [" ", "Enter"]) {
      const event = root.emit(type, keyEvent(key));
      assert(event.propagationStopped, `${type} '${key}' on a button must not reach YouTube`);
      assert(!event.defaultPrevented, `${type} '${key}' must still press the button`);
    }
    for (const key of ["k", "j", "Tab", "Escape", "ArrowLeft"]) {
      assert(!root.emit(type, keyEvent(key)).propagationStopped, `${type} '${key}' belongs to YouTube`);
    }
    for (const target of [environment.document, environment.window]) {
      assert(!target.emit(type, keyEvent(" ")).propagationStopped, "Space elsewhere stays YouTube's");
    }
  }
});

scenario("Focused overlay gives up the keyboard when it hides", () => {
  const environment = focusedEnvironment();
  const { root, controls } = environment.document.focused;
  let blurredWhileVisible = null;
  const close = controls.close;
  close.blur = () => {
    blurredWhileVisible = !root.hidden;
    close.blurCount++;
    environment.document.activeElement = null;
  };

  // Pressed, slid off and released: focused, with neither a focus ring nor a click.
  environment.document.activeElement = close;
  runNextTimeout(environment);
  assert(!root.classList.contains("is-visible"), "the overlay must fade");
  equal(close.blurCount, 1, "a faded button must not keep the keyboard");

  // A dialog has the keyboard: the controls fade, and the user's place waits for the page.
  root.emit("focusin", {});
  environment.document.pageFocused = false;
  environment.document.activeElement = close;
  runNextTimeout(environment);
  assert(!root.classList.contains("is-visible"), "the overlay must fade behind a dialog");
  equal(close.blurCount, 1, "a page without focus must not take the button's place away");
  environment.document.pageFocused = true;

  environment.document.activeElement = close;
  withdrawFocused(environment);
  equal(close.blurCount, 2, "a withdrawn overlay must not keep the keyboard");
  equal(blurredWhileVisible, true, "focus is released before the overlay is hidden");

  const elsewhere = new FakeElement("button");
  environment.document.body.appendChild(elsewhere);
  environment.window.__piplayFocusedSurface.activate();
  environment.document.activeElement = elsewhere;
  runNextTimeout(environment);
  equal(elsewhere.blurCount, 0, "focus on the page itself is none of the overlay's business");
});

scenario("The mouse never moves the keyboard onto a Focused button", () => {
  // Pressed, slid off and released, a button gets no click; with focus, the next Space would press it.
  const environment = focusedEnvironment();
  const { root } = environment.document.focused;
  const press = root.emit("mousedown", keyEvent(undefined));
  assert(press.defaultPrevented, "a press must not move focus");
  assert(!press.propagationStopped, "the press itself still reaches the page");
});

scenario("Hidden Focused controls take no clicks", () => {
  const environment = focusedEnvironment();
  const css = environment.document.getElementById("piplay-focused-surface-style").textContent
    .replace(/\/\*[\s\S]*?\*\//g, "");
  const rules = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)]
    .map(match => ({ selectors: match[1].trim().split(",").map(s => s.trim()), body: match[2] }));
  const base = rules.find(rule => rule.selectors.join() === ".piplay-focused-button");
  assert(/pointer-events: none/.test(base.body), "a button starts out of the pointer's reach");
  const clickable = rules.filter(rule => /pointer-events:(?! *none)/.test(rule.body));
  assert(clickable.length > 0, "the visible overlay must take clicks");
  for (const selector of clickable.flatMap(rule => rule.selectors)) {
    assert(selector.startsWith(".piplay-focused-overlay.is-visible "),
      `only a visible overlay may take the pointer, not '${selector}'`);
  }
});

scenario("A very short page keeps the way out: Standard view, Pin and Close", () => {
  const css = focusedEnvironment().document.getElementById("piplay-focused-surface-style").textContent;
  const short = css.slice(css.indexOf("@media (max-height: 90px)"));
  const hidden = [...short.slice(0, short.indexOf("display: none")).matchAll(/data-action="(\w+)"/g)].map(match => match[1]);
  equal(WINDOW_ACTIONS.filter(action => !hidden.includes(action)).join(","), "togglePresentation,pinToggle,close",
    "buttons left in a very short page");
  equal(hidden.length, WINDOW_ACTIONS.length - 3, "every hidden button exists");
});

scenario("Focused and Popout titles follow one rule", () => {
  const environment = focusedEnvironment();
  const { title } = environment.document.focused;
  for (const [pageTitle, shown] of input.titleCases) {
    renameDocument(environment, pageTitle);
    equal(title.textContent, shown, `title for ${JSON.stringify(pageTitle)}`);
  }
});

// The page that the look in returnScripts rests on: this address, this video, and the marks of the wait.
function waitOn(environment, id = "AAAAAAAAAAA") {
  environment.window.location.href = "https://www.youtube.com/watch?v=AAAAAAAAAAA";
  if (environment.document.player) environment.document.player.getVideoData = () => ({ video_id: id });
  return execute(environment, input.waitingLookScript);
}

scenario("A write asks again whether the page is still the one that was looked at", () => {
  const cases = {
    "another video in the player": ({ document }) => { document.player.getVideoData = () => ({ video_id: "BBBBBBBBBBB" }); },
    "a player that says nothing any more": ({ document }) => { document.player.getVideoData = undefined; },
    "another address": ({ window }) => { window.location.href = "https://www.youtube.com/watch?v=BBBBBBBBBBB"; },
    "another document": ({ window }) => { window.__piplayWait = undefined; },
    "another wait": environment => execute(environment, input.waitingLookScript.replaceAll("wait-1", "wait-2")),
    "a newer look": environment => execute(environment, input.waitingLookScript),
    "a newer look that found no video": environment => {
      const find = environment.document.querySelector;
      environment.document.querySelector = () => null;
      execute(environment, input.waitingLookScript);
      environment.document.querySelector = find;
    },
  };
  for (const [what, change] of Object.entries(cases)) {
    const environment = createEnvironment();
    waitOn(environment);
    change(environment);
    const { media } = environment.document;
    equal(execute(environment, input.returnScripts.retime).refused, "the page has moved on", what);
    equal(execute(environment, input.returnScripts.pause).refused, "the page has moved on", `${what}: pause`);
    equal(`${media.currentTime} ${media.playbackRate} ${media.writes.length} ${media.pauseCount}`, "12 1 0 0", `${what}: nothing is written or paused`);
  }
});

scenario("A write goes only onto a video that has done nothing but play since the look", () => {
  const after = (seconds, currentTime, playbackRate = 1, script = "retime", paused = false) => {
    const environment = createEnvironment();
    environment.document.media.paused = paused;
    let now = 1000;
    environment.context.performance.now = () => now;
    waitOn(environment);
    const { media } = environment.document;
    now += seconds * 1000;
    Object.assign(media, { currentTime, playbackRate });
    media.writes.length = 0;
    const { refused } = execute(environment, input.returnScripts[script]);
    equal(media.writes.length > 0, refused === undefined, `${script} after ${seconds} s at ${currentTime}: a refusal writes nothing`);
    return refused ?? "written";
  };
  equal(after(0, 12, 1, "retime", true), "written", "it stands still");
  equal(after(0.3, 12.3), "written", "it plays on");
  equal(after(4, 20), "written", "and at twice the speed, when the page was busy");
  equal(after(4, 20, 1, "retime", true), "the video has jumped", "a paused video cannot have played on");
  equal(after(4, 13, 1, "retime", true), "the video has jumped", "even one second while paused");
  equal(after(4, 13, 1, "retimeSpeedOnly", true), "written", "the speed still comes back");
  equal(after(0, 900), "the video has jumped", "a line of the transcript");
  equal(after(4, 900), "the video has jumped", "a jump on a busy page");
  equal(after(0, 0), "the video has jumped", "back to the start");
  equal(after(0.3, 900, 1, "retimeSpeedOnly"), "written", "a jump is no reason to keep the speed back");
  equal(after(0, 12, 2), "the speed has changed", "a speed picked without a press PiPlay knows");
  equal(after(0, 12, 2, "retimeSpeedOnly"), "the speed has changed", "the same without a time");
});

scenario("The answer to a write tells where the video stood and what went wrong", () => {
  const answer = change => {
    const environment = createEnvironment();
    waitOn(environment);
    change(environment.document.media);
    return JSON.parse(JSON.stringify(execute(environment, input.returnScripts.retime)));
  };
  const taken = answer(() => {});
  equal(`${taken.error} ${taken.from} ${taken.aim} ${taken.fromRate}`, "null 12 95 1", "taken");

  const thrown = answer(media => {
    for (const name of ["currentTime", "playbackRate"]) {
      const value = media[name];
      Object.defineProperty(media, name, { get: () => value, set() { throw new TypeError(`no ${name}`); } });
    }
  });
  equal(thrown.error, "TypeError: no currentTime; TypeError: no playbackRate", "both errors are told");

  const near = answer(media => { media.seekable = { length: 1, start: () => 0, end: () => 50 }; });
  equal(near.aim, 50, "the nearest place that the page can play");
});

scenario("A live stream goes to the moment on the player's clock, by the distance on the element's", () => {
  const environment = createEnvironment();
  const { media, player } = environment.document;
  // This page has been open two minutes longer than the other one, so its element counts 120 less for the same moment.
  Object.assign(media, { currentTime: 46920, seekable: { length: 1, start: () => 0, end: () => 50400 } });
  player.getCurrentTime = () => 17332214 + media.currentTime;
  player.getProgressState = () => ({ allowSeeking: true });
  const live = () => ({ video_id: "AAAAAAAAAAA", isLive: true });
  waitOn(environment);
  player.getVideoData = live;
  execute(environment, input.waitingLookScript);

  const retime = (seconds, looks = 2) => JSON.parse(JSON.stringify(execute(environment,
    input.returnScripts.retime.replace("seconds = 95", `seconds = ${seconds}`).replace("mark.looks !== 1", `mark.looks !== ${looks}`))));
  const asked = [];
  player.seekTo = (...how) => asked.push(how.join(","));
  const answer = retime(17379081);
  equal(media.currentTime, 46867, "the same moment in this page");
  equal(`${answer.from} ${answer.aim}`, "17379134 17379081", "and the answer counts as the player does");

  equal(asked.length, 0, "without its player, as far as the element reaches");

  // It stood still, so it knows the stream only up to its old end. YouTube cuts every jump there.
  player.getProgressState = () => ({ allowSeeking: true, seekableEnd: 17379500 });
  execute(environment, input.waitingLookScript);
  equal(retime(17390000, 3).aim, 17379500, "no farther than the page knows");
  equal(media.currentTime, 47286, "the old end, in this page");
  execute(environment, input.waitingLookScript);
  equal(retime(17390000, 4).waitForEdge, true, "there the time waits for the next piece");
  equal(media.currentTime, 47286, "and moves nothing");

  player.getProgressState = () => ({ allowSeeking: true, seekableEnd: 17400000 });
  equal(retime(17390000, 4).aim, 17390000, "beyond the element's reach its player gets there");
  equal(`${asked} ${media.currentTime}`, "17390000,true 47286", "and the element stays where it is");

  media.played.length = 0;
  equal(retime(17390000, 4).refused, "the video is still starting", "before it has played its clocks say nothing");
  equal(asked.length, 1, "and nobody asks the player to move");

  media.played.length = 1;
  player.getCurrentTime = undefined;
  execute(environment, input.waitingLookScript);
  equal(retime(17379081, 5).refused, "the stream tells no place", "never on the element's own clock");
  equal(media.currentTime, 47286);
});

scenario("The marks belong to one wait, and a page that had no video yet begins anew", () => {
  const environment = createEnvironment();
  const { window, document } = environment;
  window.location.href = "https://www.youtube.com/watch?v=AAAAAAAAAAA";
  const look = (id = "wait-1") => execute(environment, input.waitingLookScript.replaceAll("wait-1", id));
  const listeners = () => ["pointerdown", "pointerup", "pointercancel", "click", "keydown"]
    .reduce((sum, type) => sum + window.listenerCount(type), document.listenerCount("ratechange"));

  equal(`${look().newDocument} ${look().newDocument}`, "true false", "the first look, and the next");
  const find = document.querySelector;
  document.querySelector = () => null;
  equal(look(), null, "no video yet");
  document.querySelector = find;
  equal(look().newDocument, true, "what was told before says nothing about the video that has come");

  const one = listeners();
  equal(`${look("wait-2").look} ${listeners()}`, `1 ${one}`, "another wait counts from one and leaves nothing of the last");
});

scenario("Return scripts leave time, speed and playing alone during an ad, without a player and until the video has started", () => {
  const postures = [
    { name: "no ad", retime: true },
    { name: "ad-showing", adClass: "ad-showing", refused: "an ad is showing" },
    { name: "ad-interrupting", adClass: "ad-interrupting", refused: "an ad is showing" },
    { name: "no player", includePlayer: false, refused: "no player" },
    { name: "nothing loaded", media: { readyState: 0, played: { length: 0 } }, refused: "the video is still starting" },
    { name: "YouTube's own start", media: { readyState: 1, paused: false, played: { length: 0 } }, refused: "the video is still starting" },
    { name: "paused during YouTube's own start", media: { readyState: 1, played: { length: 0 } }, refused: "the video is still starting" },
    { name: "a video that has just begun to play", media: { paused: false }, retime: true },
    { name: "a video paused before it began", media: { played: { length: 0 } }, retime: true },
  ];
  const expected = {
    retime: { retimed: "currentTime,playbackRate", rest: "" },
    retimeSpeedOnly: { retimed: "playbackRate", rest: "" },
    pause: { retimed: "", rest: "", pauses: 1 },
    sound: { retimed: "", rest: "volume,muted" },
  };
  equal(Object.keys(input.returnScripts).sort().join(","), Object.keys(expected).sort().join(","),
    "every return script is covered");
  for (const posture of postures) {
    for (const [name, want] of Object.entries(expected)) {
      const environment = createEnvironment(posture);
      if (posture.includePlayer === false) {
        environment.document.media = new FakeMediaElement();
        environment.document.body.appendChild(environment.document.media);
        environment.document.querySelector = selector => querySelectorWithin(environment.document.documentElement, selector);
      }
      const media = environment.document.media;
      Object.assign(media, posture.media);
      waitOn(environment);
      const taken = execute(environment, input.returnScripts[name]);
      const when = `${name} with ${posture.name}`;
      const retimes = write => write === "currentTime" || write === "playbackRate";
      equal(media.writes.filter(retimes).join(","), posture.retime ? want.retimed : "", `${when}: time and speed`);
      equal(media.writes.filter(write => !retimes(write)).join(","), want.rest, `${when}: other writes`);
      if (name !== "sound") equal(taken.refused, posture.refused, `${when}: says why the page could not take it`);
      equal(`${media.playCount} ${media.pauseCount}`, `0 ${posture.retime && want.pauses || 0}`, `${when}: plays and pauses`);
    }
  }
});

scenario("The playback read tells whose position it is, and an ad's clock from the video's", () => {
  const read = (options, player) => {
    const environment = createEnvironment(options);
    environment.window.location.href = "https://www.youtube.com/watch?v=BBBBBBBBBBB";
    Object.assign(environment.document.player, player);
    environment.document.media.currentTime = 12.9;
    environment.document.media.playbackRate = 1.5;
    const written = environment.document.media.writes.length;
    // Through JSON, as WebView2 hands it over.
    const state = JSON.parse(JSON.stringify(execute(environment, input.readStateScript)));
    equal(environment.document.media.writes.length, written, "a read changes nothing");
    return state;
  };
  const named = { getVideoData: () => ({ video_id: "AAAAAAAAAAA" }), getCurrentTime: () => 200.9 };

  const plain = read({}, named);
  equal(`${plain.documentUrl.slice(-11)} ${plain.videoId}`, "BBBBBBBBBBB AAAAAAAAAAA", "the address and the player can differ");
  equal(`${plain.currentTime} ${plain.playbackRate}`, "12 1.5", "without an ad the element tells time and speed");

  for (const adClass of ["ad-showing", "ad-interrupting"]) {
    const ad = read({ adClass }, named);
    equal(`${ad.currentTime} ${ad.playbackRate} ${ad.videoId}`, "200 null AAAAAAAAAAA", `${adClass}: the video's time, not the ad's`);
    equal(`${ad.paused} ${ad.volume} ${ad.muted}`, "true 1 false", `${adClass}: the rest is the player's`);
    for (const [what, getCurrentTime] of [
      ["no method", undefined], ["an error", () => { throw new Error("no"); }], ["no number", () => NaN], ["nothing", () => undefined],
    ]) {
      equal(read({ adClass }, { ...named, getCurrentTime }).currentTime, null, `${adClass}: ${what} is an unknown time`);
    }
  }
  for (const [what, getVideoData] of [
    ["no method", undefined], ["an error", () => { throw new Error("no"); }], ["nothing", () => undefined], ["no video", () => ({})],
  ]) {
    const silent = read({}, { getVideoData });
    equal(`${silent.videoId ?? null} ${silent.currentTime}`, "null 12", `${what}: the read still works`);
    assert("videoId" in silent, "WebView2 must hand a missing name over as null, as the write compares it");
  }

  // A live stream: the element counts from the page's own start, the player from the stream's.
  const stream = (allowSeeking, player = {}, options = {}) => read(options, {
    getVideoData: () => ({ video_id: "AAAAAAAAAAA", isLive: true }), getCurrentTime: () => 17379081.4,
    getProgressState: () => ({ allowSeeking }), ...player,
  }).currentTime;
  equal(stream(true), 17379081, "the player's clock, not the element's 12");
  equal(stream(true, {}, { adClass: "ad-showing" }), 17379081, "during an ad too");
  equal(stream(false), null, "a stream that cannot be rewound has no place");
  equal(stream(false, {}, { adClass: "ad-showing" }), 17379081, "an ad cannot be rewound, which says nothing about the stream");
  equal(stream(true, { getProgressState: undefined }), 17379081, "a player that does not say can be rewound");
  equal(stream(true, { getCurrentTime: undefined }), null, "never the element's clock instead");

  const first = {
    getVideoData: () => ({ video_id: "AAAAAAAAAAA", isLive: true }), getCurrentTime: () => 0.2,
    getProgressState: () => ({ allowSeeking: true, seekableEnd: 7435.8 }),
  };
  const beginning = read({}, first);
  equal(beginning.currentTime, 0, "return still sees second zero");
  equal(beginning.liveEdge, 7435, "the Popout can name the live picture in its address");
  equal(read({}, { ...first, getCurrentTime: () => 1 }).liveEdge, null, "one second has its own place");
  equal(read({ adClass: "ad-showing" }, first).liveEdge, null, "never read the end of an ad as live");
  equal(read({}, { ...first, getProgressState: () => ({ allowSeeking: false, seekableEnd: 7435 }) }).liveEdge, null,
    "never name a place for a stream that cannot be rewound");

  // Just after a video was picked, wherever it is going to start.
  const early = (readyState, currentTime, paused, played, inPlayer, isLive) => {
    const environment = createEnvironment();
    environment.document.player.getCurrentTime = () => inPlayer;
    environment.document.player.getVideoData = () => ({ isLive });
    Object.assign(environment.document.media, { readyState, currentTime, paused, played: { length: played } });
    const state = JSON.parse(JSON.stringify(execute(environment, input.readStateScript)));
    return `${state.currentTime} ${state.hasPlayed}`;
  };
  equal(early(0, 0, true, 0, 60), "null false", "nothing loaded: zero is no position");
  equal(early(1, 0, false, 0, 60), "60 false", "YouTube is still moving it to its start, which the player knows");
  equal(early(1, 0, false, 0, 754), "754 false", "someone picks another place meanwhile");
  equal(early(4, 0.4, false, 1, 60), "0 true", "it plays: zero is the beginning");
  equal(early(4, 0, true, 0, 60), "60 false", "it was paused before it played, and the element tells zero");
  equal(early(4, 0, true, 0, 16261825, true), "16261825 false", "a live stream that has not played yet");
});

scenario("Return scripts say no when the page has no video", () => {
  for (const [name, script] of Object.entries(input.returnScripts)) {
    const environment = createEnvironment({ includePlayer: false });
    environment.document.querySelector = () => null;
    const answer = execute(environment, script);
    equal(name === "sound" ? answer : answer.refused, name === "sound" ? false : "no video", name);
  }
});

scenario("On a Shorts page every script reaches the Short, not the hidden watch player", () => {
  const page = pathname => {
    const environment = createEnvironment({ pathname });
    const { document } = environment;
    const watch = document.media;
    const short = new FakeMediaElement();
    short.paused = watch.paused = false;
    short.currentTime = 7;
    const player = new FakeElement("div", { id: "shorts-player", classes: ["html5-video-player"] });
    player.appendChild(short);
    document.body.appendChild(player);
    document.player.getVideoData = () => ({ video_id: "watch" });
    player.getVideoData = () => ({ video_id: "short" });
    environment.window.location.href = `https://www.youtube.com${pathname}`;
    execute(environment, input.waitingLookScript);
    return { environment, watch, short };
  };
  for (const [pathname, wanted, other] of [["/shorts/abc", "short", "watch"], ["/watch", "watch", "short"]]) {
    const { environment, ...players } = page(pathname);
    equal(execute(environment, input.suppressScript), true, `${pathname}: silenced`);
    equal(`${players[wanted].paused} ${players[wanted].muted}`, "true true", `${pathname}: the playing video stops`);
    equal(`${players[other].paused} ${players[other].muted}`, "false false", `${pathname}: the other one is left alone`);
    const state = execute(environment, input.readStateScript);
    equal(`${state.currentTime} ${state.videoId}`, `${players[wanted].currentTime} ${wanted}`, `${pathname}: position and whose it is`);
    for (const [name, script] of Object.entries(input.returnScripts)) {
      const { environment: fresh, ...both } = page(pathname);
      const untouched = both[other].writes.length;
      const touches = media => media.writes.length + media.pauseCount, before = touches(both[wanted]);
      execute(fresh, script.replace("watch?v=AAAAAAAAAAA", pathname.slice(1)).replace('"AAAAAAAAAAA"', `"${wanted}"`));
      assert(touches(both[wanted]) > before, `${pathname}: ${name} reaches the video`);
      equal(`${both[other].writes.length} ${both[other].playCount} ${both[other].pauseCount}`, `${untouched} 0 0`,
        `${pathname}: ${name} leaves the other one alone`);
    }
  }
});

scenario("Focused title follows a late title change and never becomes markup", () => {
  const environment = createEnvironment();
  environment.document.title = "First video - YouTube";
  execute(environment, input.focusedScript);
  authorizeFocused(environment);
  const { title } = environment.document.focused;
  equal(title.textContent, "First video", "title without the site suffix");

  // In-page navigation: the address changes first, the title only later.
  environment.window.emit("yt-navigate-finish");
  [...environment.timers.values()].filter(timer => timer.delay === 0).forEach(timer => timer.callback());
  equal(title.textContent, "First video", "the old title stays until YouTube renames the page");
  renameDocument(environment, "Second <img src=x onerror=alert(1)> video - YouTube");
  equal(title.textContent, "Second <img src=x onerror=alert(1)> video", "late title, as text");
  equal(title.children.length, 0, "a title must never turn into elements");
  renameDocument(environment, "YouTube");
  equal(title.textContent, "", "the bare site name is not a video title");

  withdrawFocused(environment);
  equal(environment.observers.filter(observer => observer.target === environment.document.head).length, 0,
    "a withdrawn overlay must stop watching the title");
  environment.document.title = "Third video - YouTube";
  environment.window.__piplayFocusedSurface.activate();
  equal(environment.document.focused.title.textContent, "Third video", "reactivation reads the current title");
});

scenario("Focused surface buildRoot, configure, pause reveal, and idle-fade attention gating", () => {
  const environment = createEnvironment();
  equal(environment.document.getElementById("piplay-focused-overlay"), null,
    "overlay must not exist before Focused script runs");

  execute(environment, input.focusedScript);
  authorizeFocused(environment);

  const focused = environment.document.focused;
  assert(focused && focused.root, "buildRoot() must create and attach #piplay-focused-overlay");
  let { root, controls, title } = focused;
  assert(title && title.isConnected, "buildRoot() must attach the title");

  const assertPaintsIcon = (name, when) => {
    const [svg, ...rest] = controls[name].children;
    assert(svg && rest.length === 0, `${when} '${name}' must hold exactly one icon`);
    equal(svg.namespaceURI, SVG_NAMESPACE, `${when} '${name}' icon namespace`);
    assert(svg.children.length > 0 && svg.children.every(shape => shape.namespaceURI === SVG_NAMESPACE),
      `${when} '${name}' icon must hold SVG shapes`);
  };
  for (const name of WINDOW_ACTIONS) assertPaintsIcon(name, "initial");
  equal(controls.togglePresentation.title, "Switch to Standard view", "view title");
  equal(controls.saveProfile.title, "Save as profile", "save title");
  equal(controls.pinToggle.title, "Pin popout on top", "initial pin title");
  equal(controls.pinToggle.getAttribute("aria-label"), "Pin popout on top", "initial pin aria-label");
  equal(controls.pinToggle.getAttribute("aria-pressed"), "false", "initial pin aria-pressed");
  equal(controls.fullscreenToggle.title, "Expand popout", "initial fullscreen title");
  equal(controls.fullscreenToggle.getAttribute("aria-pressed"), "false", "initial fullscreen aria-pressed");
  equal(controls.fullscreenToggle.dataset.piplayIcon, "expand", "initial fullscreen icon");

  const style = environment.document.getElementById("piplay-focused-surface-style");
  assert(style && style.textContent.includes("object-fit: contain !important"),
    "Focused style must preserve aspect ratio with object-fit: contain !important");
  assert(style && style.textContent.includes("ytd-popup-container") && style.textContent.includes("2147483647"),
    "Focused style must keep native YouTube popup containers above #movie_player");
  assert(!style.textContent.toLowerCase().includes("object-fit: cover"),
    "Focused style must never crop with object-fit: cover");

  withdrawFocused(environment);
  assert(!environment.document.documentElement.classList.contains("piplay-focused-active"),
    "the withdrawal must take the Focused surface classes away immediately");
  environment.window.__piplayFocusedSurface.activate();
  assert(environment.document.documentElement.classList.contains("piplay-focused-active"),
    "activate() must restore Focused surface classes");
  authorizeFocused(environment);
  ({ root, controls, title } = environment.document.focused);   // the withdrawal took the first ones away

  execute(environment, input.focusedConfigurePinnedMaxScript);
  equal(root.style.getPropertyValue("--piplay-accent"), "#FF5500", "configured accent color");
  equal(controls.pinToggle.getAttribute("aria-pressed"), "true", "pinned aria-pressed");
  equal(controls.pinToggle.getAttribute("aria-label"), "Unpin popout from top", "pinned aria-label");
  equal(controls.pinToggle.title, "Unpin popout from top", "pinned title");
  equal(controls.fullscreenToggle.getAttribute("aria-pressed"), "true", "maximized aria-pressed");
  equal(controls.fullscreenToggle.title, "Restore popout", "maximized title");
  equal(controls.fullscreenToggle.dataset.piplayIcon, "restore", "maximized icon");
  assertPaintsIcon("fullscreenToggle", "maximized");

  execute(environment, input.focusedConfigureUnpinnedRestoreScript);
  equal(controls.pinToggle.getAttribute("aria-pressed"), "false", "unpinned aria-pressed");
  equal(controls.pinToggle.getAttribute("aria-label"), "Pin popout on top", "unpinned aria-label");
  equal(controls.pinToggle.title, "Pin popout on top", "unpinned title");
  equal(controls.fullscreenToggle.getAttribute("aria-pressed"), "false", "restored aria-pressed");
  equal(controls.fullscreenToggle.title, "Expand popout", "restored title");
  equal(controls.fullscreenToggle.dataset.piplayIcon, "expand", "restored icon");

  root.emit("click", Object.assign(actionEvent(controls.pinToggle, true), { detail: 1 }));
  equal(controls.pinToggle.blurCount, 1, "pointer click must blur the button");

  const plate = root.querySelector(".piplay-focused-plate");
  plate.hovered = true;
  runNextTimeout(environment);
  assert(root.classList.contains("is-visible"), "a pointer resting on the plate must prevent idle fade");

  plate.hovered = false;
  environment.document.activeElement = controls.close;
  controls.close.focusVisible = true;
  equal(runNextTimeout(environment), 250, "attention hold must poll after 250ms");
  assert(root.classList.contains("is-visible"), "focus-visible control must prevent idle fade");

  controls.close.focusVisible = false;
  environment.document.activeElement = null;
  runNextTimeout(environment);
  assert(!root.classList.contains("is-visible"), "clearing attention must allow idle fade to hide overlay");

  const media = environment.document.media;
  media.play();
  assert(root.classList.contains("is-visible"), "transition to playing must reveal overlay");
  runNextTimeout(environment);
  assert(!root.classList.contains("is-visible"), "idle fade must hide overlay during playback");
  media.pause();
  assert(root.classList.contains("is-visible"), "transition to paused must reveal overlay");
  runNextTimeout(environment);

  environment.document.emit("keydown", { isTrusted: true });
  assert(root.classList.contains("is-visible"), "a key must reveal the overlay");
  runNextTimeout(environment);
  environment.document.emit("pointermove", { isTrusted: true });
  assert(root.classList.contains("is-visible"), "the pointer must reveal the overlay");
  equal(media.writes.join(","), "", "nothing above may write to the video");
  equal(environment.document.nativePlay.clickCount, 0, "nothing above may click YouTube's Play");
});

function expectStar(environment, saved, when) {
  const star = environment.document.focused.controls.saveProfile;
  const label = saved ? "Saved. Edit this profile" : "Save as profile";
  equal(star.getAttribute("aria-label"), label, `${when}: star aria-label`);
  equal(star.title, label, `${when}: star title`);
  equal(star.children.length, 1, `${when}: one icon`);
  const shape = star.children[0].children[0];
  equal(shape.getAttribute("fill"), saved ? "currentColor" : null, `${when}: star fill`);
  assert(/^M12 3\.6l/.test(shape.getAttribute("d")), `${when}: still the star`);
}

scenario("Focused star follows the saved flag without bringing the controls up", () => {
  const environment = focusedEnvironment();
  const { root } = environment.document.focused;
  const visible = () => root.classList.contains("is-visible");
  expectStar(environment, false, "a page that is not saved");
  runNextTimeout(environment);
  equal(visible(), false, "the controls have faded");

  execute(environment, input.focusedConfigureSavedScript);
  expectStar(environment, true, "a saved page");
  equal(visible(), false, "a saved page alone must not show the controls");
  execute(environment, input.focusedConfigureUnsavedScript);
  expectStar(environment, false, "the next page");
  equal(visible(), false, "leaving a saved page must not show them either");
  equal(environment.timers.size, 0, "nor leave a fade to run");

  execute(environment, input.focusedConfigureSavedPinnedScript);
  expectStar(environment, true, "saved and pinned at once");
  equal(visible(), true, "a Pin change still shows the controls");
});

scenario("Focused star keeps its answer through a page load, a rebuilt overlay and a view switch", () => {
  const loaded = createEnvironment();
  execute(loaded, input.focusedSavedScript);
  authorizeFocused(loaded);
  expectStar(loaded, true, "a new page");

  const environment = focusedEnvironment();
  const first = environment.document.focused.root;
  execute(environment, input.focusedConfigureSavedScript);
  environment.document.body.replaceChildren(environment.document.player);
  environment.window.emit("yt-navigate-finish");
  [...environment.timers.values()].filter(timer => timer.delay === 0).forEach(timer => timer.callback());
  assert(environment.document.focused.root !== first, "the overlay must have been rebuilt");
  expectStar(environment, true, "a rebuilt overlay");

  withdrawFocused(environment);
  execute(environment, input.focusedConfigureUnsavedScript);
  environment.window.__piplayFocusedSurface.activate();
  expectStar(environment, false, "back from the Standard view");
});

scenario("Focused selector failure withdraws harmlessly and reports inactive", () => {
  const environment = createEnvironment({ includePlayer: false });
  execute(environment, input.focusedScript);
  authorizeFocused(environment);

  assert(!environment.document.documentElement.classList.contains("piplay-focused-active"),
    "missing player must leave the ordinary page inactive");
  equal(environment.messages.length, 1, "missing player must produce one requested state handshake");
  const message = JSON.parse(environment.messages[0]);
  equal(message.type, "state", "selector failure handshake type");
  equal(message.active, false, "selector failure must report inactive");
  equal(environment.timers.size, 0, "selector failure must not leave a timer running");
});

// --- What the window sends to open the Focused view and to take it away again ---

function leftovers(environment) {
  const { document } = environment;
  return [
    document.getElementById("piplay-focused-overlay") && "overlay",
    document.getElementById("piplay-focused-surface-style") && "style",
    document.documentElement.classList.contains("piplay-focused-active") && "class",
    [...environment.timers.values()].some(timer => timer.delay > 0) && "timer",
    environment.observers.some(observer => observer.target === document.head) && "title observer",
    environment.document.media.listenerCount("play") > 0 && "video listener",
  ].filter(Boolean).join(",");
}

// YouTube goes on changing its page: it navigates, and it replaces its player.
function pageGoesOn(environment) {
  environment.window.emit("yt-navigate-finish");
  for (const observer of environment.observers) {
    if (observer.target === environment.document.documentElement) observer.callback([{ target: environment.document.body }]);
  }
  for (const [id, timer] of [...environment.timers]) {
    if (timer.delay === 0) { environment.timers.delete(id); timer.callback(); }
  }
}

const states = environment => environment.messages.map(message => JSON.parse(message))
  .filter(message => message.type === "state").map(message => message.active).join(",");

scenario("One script opens the Focused surface, and one leaves nothing of it in the page", () => {
  const environment = createEnvironment();
  equal(leftovers(environment), "", "before");
  equal(execute(environment, input.focusedOpenScript), true, "the page takes it");
  equal(leftovers(environment), "overlay,style,class,timer,title observer,video listener", "open");
  equal(states(environment), "true", "the page says so once");

  withdrawFocused(environment);
  equal(leftovers(environment), "", "withdrawn");
  pageGoesOn(environment);
  equal(leftovers(environment), "", "and it stays away while YouTube's page goes on");

  equal(execute(environment, input.focusedOpenScript), true, "the page takes it again");
  equal(leftovers(environment), "overlay,style,class,timer,title observer,video listener", "open again");
  assertPlaybackUntouched(environment, "after opening twice");
});

scenario("An opening that the page gets to late is gone with the withdrawal behind it", () => {
  // The browser runs scripts in the order they were sent, however long the page was busy.
  const environment = createEnvironment();
  for (const script of [input.focusedOpenScript, input.focusedWithdrawScript, input.focusedOpenScript, input.focusedWithdrawScript]) {
    execute(environment, script);
  }
  equal(leftovers(environment), "", "given up twice");
  equal(execute(environment, input.focusedShownScript), false, "a late question brings nothing back");
  equal(leftovers(environment), "", "still nothing");
  execute(environment, input.focusedOpenScript);
  assert(leftovers(environment).startsWith("overlay"), "the last word holds the other way round too");
});

scenario("A page that has lost PiPlay's handle still gives the Focused surface back", () => {
  for (const lose of [window => { window.__piplayFocusedSurface = undefined; }, window => {
    Object.defineProperty(window, "__piplayFocusedSurface", { value: undefined, writable: false, configurable: true });
  }]) {
    const environment = createEnvironment();
    execute(environment, input.focusedOpenScript);
    lose(environment.window);
    equal(execute(environment, input.focusedShownScript), false, "nothing to talk to counts as not shown");
    withdrawFocused(environment);
    equal(leftovers(environment), "", "withdrawn without the handle");
    pageGoesOn(environment);
    equal(leftovers(environment), "", "for good");
  }
});

scenario("The buttons come up as things are, not as they were when the page got the script", () => {
  const environment = createEnvironment();
  execute(environment, input.focusedScript);   // with the page, when it was neither saved nor pinned
  let atFirstSight = null;
  environment.window.chrome.webview.postMessage = () => {
    const { controls } = environment.document.focused;
    atFirstSight = `${controls.saveProfile.title}; ${controls.pinToggle.title}; ${controls.pinToggle.getAttribute("aria-pressed")}`;
  };
  equal(execute(environment, input.focusedOpenSavedPinnedScript), true, "the page takes it");
  equal(atFirstSight, "Saved. Edit this profile; Unpin popout from top; true", "the star and the Pin at first sight");
});

scenario("The second click of a double click on the bar presses none of the buttons that come up under it", () => {
  const environment = createEnvironment();
  const requests = () => environment.messages.map(message => JSON.parse(message))
    .filter(message => message.type === "request").map(message => message.action).join(",");
  const click = (name, pointerType) => {
    const { root, controls } = environment.document.focused;
    root.emit("click", Object.assign(actionEvent(controls[name], true), { pointerType }));
  };
  execute(environment, input.focusedOpenScript);
  click("settings", "mouse");
  equal(requests(), "", "they have just come up");
  click("settings", "");
  equal(requests(), "settings", "a key or a screen reader finds them first, and means them");
  environment.time.now += 599;
  click("pinToggle", "touch");
  equal(requests(), "settings", "still within the double click");
  environment.time.now += 1;
  click("pinToggle", "mouse");
  equal(requests(), "settings,pinToggle", "and then they work");

  execute(environment, input.focusedConfigurePinnedMaxScript);
  click("saveProfile", "mouse");
  equal(requests(), "settings,pinToggle,saveProfile", "a change is no reason to wait again");
  withdrawFocused(environment);
  execute(environment, input.focusedOpenScript);
  click("close", "mouse");
  equal(requests(), "settings,pinToggle,saveProfile", "coming up again is");
});

scenario("The Focused check repairs an empty overlay or a missing button before confirming it", () => {
  for (const missing of ["all", "saveProfile", "settings", "togglePresentation", "pinToggle", "fullscreenToggle", "close"]) {
    const environment = createEnvironment();
    execute(environment, input.focusedOpenScript);
    const { root, controls } = environment.document.focused;
    if (missing === "all") root.replaceChildren();
    else controls[missing].remove();
    equal(execute(environment, input.focusedShownScript), true, missing + ": repaired");
    equal(Object.keys(environment.document.focused.controls).length, 6, missing + ": all buttons are back");
    assertPlaybackUntouched(environment, missing);
  }
});

scenario("A page refusing replacement buttons gives the bar back until it accepts them", () => {
  const environment = createEnvironment();
  execute(environment, input.focusedOpenScript);
  environment.document.focused.root.replaceChildren();
  environment.document.body.appendChild = () => { throw new Error("No replacement"); };
  equal(execute(environment, input.focusedShownScript), false, "no buttons means no Focused view");
  equal(states(environment), "true,false", "the page tells the window");
  delete environment.document.body.appendChild;
  equal(execute(environment, input.focusedShownScript), true, "the next check restores it");
  equal(states(environment), "true,false,true", "the window hears about the repair");
});

scenario("Half a surface is none, and the next question brings up the whole", () => {
  const refuse = () => { throw new Error("The page refuses it."); };
  for (const part of ["head", "body"]) {   // the style, and the buttons
    const environment = createEnvironment();
    const { document } = environment;
    document[part].appendChild = refuse;
    execute(environment, input.focusedOpenScript);
    equal(states(environment), "false", `${part}: the window hears that it is not there, and keeps its bar`);
    assert(!document.documentElement.classList.contains("piplay-focused-active"), `${part}: YouTube's page keeps its own layout`);
    equal(execute(environment, input.focusedShownScript), false, `${part}: still refused`);

    delete document[part].appendChild;
    equal(execute(environment, input.focusedShownScript), true, `${part}: taken now`);
    equal(states(environment), "false,true", `${part}: and told`);
  }
});

scenario("A page that does not take PiPlay's scripts says so and gets no listeners", () => {
  const listening = environment => ["pointerdown", "pointermove", "keydown", "click", "yt-navigate-finish"]
    .reduce((sum, type) => sum + environment.window.listenerCount(type) + environment.document.listenerCount(type), 0) +
    environment.observers.length;
  const refusals = {
    locked: (window, name) => Object.defineProperty(window, name, { value: undefined, writable: false, configurable: true }),
    swallowed: (window, name) => Object.defineProperty(window, name, { get: () => null, set() {}, configurable: true }),
  };
  for (const [how, refuse] of Object.entries(refusals)) {
    for (const [name, script] of [["__piplaySurfaceDrag", input.passiveOpenScript], ["__piplayFocusedSurface", input.focusedOpenScript]]) {
      const environment = createEnvironment();
      refuse(environment.window, name);
      let answer;
      try { answer = execute(environment, script); } catch (_) { answer = null; }   // the browser's answer to an error
      assert(answer !== true, `${name}, ${how}: not taken`);
      equal(listening(environment), 0, `${name}, ${how}: listeners`);
      equal(leftovers(environment), "", `${name}, ${how}: nothing in the page`);

      delete environment.window[name];
      equal(execute(environment, script), true, `${name}, ${how}: the next try can succeed`);
      assert(listening(environment) > 0, `${name}, ${how}: now it listens`);
    }
  }
});

scenario("A page that lost the drag handle and gets it again moves the window once", () => {
  const environment = createEnvironment();
  execute(environment, input.passiveOpenScript);
  environment.window.__piplaySurfaceDrag = undefined;
  equal(execute(environment, input.passiveReopenScript), true, "taken again");
  const { media, player } = environment.document;
  environment.window.emit("pointerdown", pointerEvent(media, player));
  environment.window.emit("pointermove", pointerEvent(media, player, { clientX: 20 }));
  equal(environment.messages.map(message => JSON.parse(message).documentToken).join(","), input.replacementDocumentToken,
    "one request, with the token that counts");
});

scenario("Standard stays Standard on a later playlist track", () => {
  const environment = createEnvironment();
  execute(environment, input.focusedScript);
  authorizeFocused(environment);
  const active = () => environment.document.documentElement.classList.contains("piplay-focused-active");
  equal(active(), true, "Focused before switching");
  withdrawFocused(environment);
  equal(active(), false, "Standard immediately after switching");
  environment.window.emit("yt-navigate-finish");
  const installs = [...environment.timers.values()].filter(timer => !timer.interval && timer.delay === 0);
  installs.forEach(timer => timer.callback());
  equal(active(), false, "Standard should survive SPA navigation");
});

if (failures.length) {
  process.stderr.write(`\n${failures.join("\n\n")}\n`);
  process.exitCode = 1;
} else {
  process.stdout.write(`DOM HARNESS PASS (${passed} scenarios)\n`);
}

