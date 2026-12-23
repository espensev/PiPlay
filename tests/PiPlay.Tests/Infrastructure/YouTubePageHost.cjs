"use strict";

// A YouTube page that runs PiPlay's own scripts. YouTubePage.cs starts it and sends one JSON line per
// request: { page, open } makes a page, { page, run } runs a script in it as WebView2 would, and
// { page, does } lets the test act as YouTube or as the person in front of it, with `page` in reach.

const vm = require("node:vm");
const readline = require("node:readline");
const pages = new Map();

class Events {
  constructor() { this.listeners = []; }
  addEventListener(type, listener) { this.listeners.push({ type, listener }); }
  removeEventListener(type, listener) {
    this.listeners = this.listeners.filter(l => l.type !== type || l.listener !== listener);
  }
  emit(type, event) { for (const l of this.listeners.filter(l => l.type === type)) l.listener({ type, ...event }); }
}

// An element that only knows what it is called: enough for closest(".a,.b").
const element = (names, more = {}) => ({
  closest(list) { return list.split(",").some(one => names.includes(one.trim())) ? this : null; },
  ...more,
});

// Which key it is, for the keys that write the same on every keyboard. A test names the others.
const keyCodes = { Enter: 13, " ": 32, End: 35, Home: 36, ArrowLeft: 37, ArrowUp: 38, ArrowRight: 39, ArrowDown: 40 };
const keyCodeOf = key => keyCodes[key] ?? (/^[a-z0-9]$/i.test(key) ? key.toUpperCase().charCodeAt(0) : 0);

class Page {
  constructor({ address, video, at }) {
    this.adClasses = new Set();
    this.player = Object.assign(element(["#movie_player", ".html5-video-player"]), {
      classList: { contains: name => this.adClasses.has(name) },
      getVideoData: () => ({ video_id: this.video, isLive: !!this.stream }),
      getCurrentTime: () => this.videoTime ?? this.media.currentTime + (this.stream ? this.stream.ahead : 0),
      // The player reaches the whole stream, the element only an hour past where its page has been (measured).
      seekTo: seconds => {
        this.writes.push(`${this.video} seekTo=${seconds}`);
        this.goesTo(seconds - (this.stream ? this.stream.ahead : 0));
      },
      // While an ad shows this is the ad's, also on a stream (measured).
      getProgressState: () => ({
        allowSeeking: !this.adClasses.size && (!this.stream || this.stream.rewinds),
        seekableEnd: this.stream ? this.stream.knownEnd + this.stream.ahead : this.media.duration,
      }),
    });
    this.load(address, video, at);
  }

  /** A new document, as after a click on a link that leaves the page, or a reload. */
  load(address, video, at = 0) {
    this.window = new Events();
    this.document = new Events();
    this.address = address;
    this.adClasses.clear();
    this.videoTime = undefined;
    this.now = 0;
    this.setVideo(video, at);
    const page = this;
    this.document.querySelector = selector => /video/.test(selector) && page.hasVideo
      && !selector.startsWith("#shorts") ? page.media : null;
    const world = {
      document: this.document, URL, Number, Math, String, JSON, Object,
      location: { get href() { return page.address; }, get pathname() { return new URL(page.address).pathname; } },
      performance: { now: () => page.now },
    };
    world.window = Object.assign(this.window, { location: world.location, document: this.document });
    this.context = vm.createContext(world);
  }

  /** What YouTube does inside the page: the same document, another video in the player. */
  setVideo(video, at = 0) {
    const page = this;
    this.video = video;
    this.hasVideo = true;
    this.writes = [];
    const values = { currentTime: at, playbackRate: 1 };
    this.media = Object.assign(new Events(), {
      paused: false, readyState: 4, played: { length: 1 }, duration: 635, volume: 0.4, muted: false,
      seekable: { length: 1, start: () => 0, end: () => page.media.duration },
      closest: () => page.player,
      play() { this.paused = false; if (this.readyState > 2) this.played.length = 1; return { catch() {} }; },
      pause() { this.paused = true; },
    });
    for (const name of Object.keys(values)) {
      Object.defineProperty(this.media, name, {
        get: () => values[name],
        set: value => {
          this.writes.push(`${this.video} ${name}=${value}`);
          if (this.refuses === "throws") throw new TypeError("refused");
          if (this.refuses === "ignores") return;
          if (name === "currentTime" && this.stream) this.goesTo(Math.min(value, this.stream.reaches));
          else values[name] = value;
        },
      });
    }
    this.values = values;
  }

  /** A live stream: the player counts from its start, `ahead` of what this page's element tells. */
  goesLive(ahead, element, rewinds = true) {
    this.stream = { ahead, rewinds, reaches: 0, knownEnd: Infinity };
    this.goesTo(element);
    this.media.seekable.end = () => this.stream.reaches;
    this.media.duration = Infinity;
  }

  goesTo(element) {
    this.values.currentTime = element;
    if (!this.stream) return;
    // YouTube cuts a jump at the end that the page knows of. With the piece it gets there the page learns the new one.
    this.values.currentTime = Math.min(element, this.stream.knownEnd);
    this.stream.reaches = Math.max(this.stream.reaches, this.values.currentTime + 3600);
    this.learnsTheEnd();
  }

  /** The stream runs on, and the page stands still: it knows only the old end (measured over 160 seconds). */
  runsOn(knownEnd) { this.stream.knownEnd = knownEnd; }
  learnsTheEnd() { this.stream.knownEnd = Infinity; }

  ad(shows) {
    if (shows) this.adClasses.add("ad-showing"); else this.adClasses.delete("ad-showing");
  }

  press(names, more) { this.input("pointerdown", names, more); this.input("pointerup", names, more); this.input("click", names, more); }
  input(type, names, more = {}) {
    const target = element(names, more.target);
    this.window.emit(type, { isTrusted: true, button: 0, keyCode: keyCodeOf(more.key), target, composedPath: () => [target], ...more, target });
  }
  key(key, more = {}) { this.input("keydown", [], { key, ...more }); }

  /** Someone sets the speed in YouTube's menu. */
  pickSpeed(rate) { this.press([".ytp-settings-menu"]); this.youTubeSetsSpeed(rate); }
  youTubeSetsSpeed(rate) { this.values.playbackRate = rate; this.document.emit("ratechange", { target: this.media }); }
}

function answer({ page: id, open, run, does }) {
  if (open) { pages.set(id, new Page(open)); return "null"; }
  const page = pages.get(id);
  // WebView2 answers "null" for undefined, and for a script that throws.
  if (run !== undefined) {
    try { return JSON.stringify(vm.runInContext(run, page.context)) ?? "null"; } catch { return "null"; }
  }
  return JSON.stringify(new Function("page", `return (${does});`)(page)) ?? "null";
}

readline.createInterface({ input: process.stdin }).on("line", line => {
  let reply;
  try { reply = { value: answer(JSON.parse(line)) }; } catch (e) { reply = { error: String(e && e.stack || e) }; }
  process.stdout.write(JSON.stringify(reply) + "\n");
});
