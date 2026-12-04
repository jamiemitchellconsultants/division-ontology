import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

// graph-navigation-mark.js is a classic page script, so it runs here against a small DOM fake that knows only the
// selectors the script uses.
const source = fs.readFileSync(new URL('../runtime/RuntimeKnowledge.Web/wwwroot/graph-navigation-mark.js', import.meta.url), 'utf8');

class Element {
  constructor(tag, attributes = {}) {
    this.tagName = tag.toUpperCase();
    this.attributes = new Map(Object.entries(attributes));
    this.children = [];
    this.parentElement = null;
  }
  append(...children) {
    for (const child of children) {
      child.parentElement = this;
      this.children.push(child);
    }
    return this;
  }
  hasAttribute(name) { return this.attributes.has(name); }
  setAttribute(name, value) { this.attributes.set(name, String(value)); }
  removeAttribute(name) { this.attributes.delete(name); }
  matchesPart(part) {
    const [, tag, rest] = /^([a-z0-9]*)(.*)$/i.exec(part);
    if (tag && tag.toUpperCase() !== this.tagName) return false;
    for (const [, kind, name] of rest.matchAll(/([.[])([^.[\]=]+)(?:=[^\]]*)?\]?/g)) {
      if (kind === '.' && !(this.attributes.get('class') ?? '').split(' ').includes(name)) return false;
      if (kind === '[' && !this.attributes.has(name)) return false;
    }
    return true;
  }
  matches(selector) {
    const parts = selector.split(' ');
    if (!this.matchesPart(parts.pop())) return false;
    let node = this.parentElement;
    while (parts.length && node) {
      if (node.matchesPart(parts[parts.length - 1])) parts.pop();
      node = node.parentElement;
    }
    return parts.length === 0;
  }
  closest(selector) {
    for (let node = this; node; node = node.parentElement) if (node.matches(selector)) return node;
    return null;
  }
  *walk() {
    for (const child of this.children) {
      yield child;
      yield* child.walk();
    }
  }
}

function page({ navigator = {} } = {}) {
  const el = (tag, attributes) => new Element(tag, attributes);
  const header = el('header').append(el('nav').append(el('a', { href: '' })));
  const form = el('form').append(el('textarea'));
  const host = el('div', { class: 'graph-diagram', 'data-graph-diagram': '' });
  const restore = el('button');
  const frame = el('div', { class: 'graph-explorer' }).append(el('div', { class: 'graph-stage' }).append(restore, host), form);
  const already = el('aside', { inert: '' });
  const main = el('main').append(frame, already);
  const app = el('div', { id: 'app' }).append(header, main);
  const script = el('script');
  const body = el('body').append(app, script);
  const html = el('html').append(el('head'), body);
  const listeners = [];
  const document = {
    documentElement: html, body, activeElement: body,
    addEventListener: (type, listener, capture) => listeners.push({ type, listener, capture: !!capture }),
    removeEventListener: (type, listener, capture) => {
      const index = listeners.findIndex(item => item.type === type && item.listener === listener && item.capture === !!capture);
      if (index >= 0) listeners.splice(index, 1);
    },
    querySelector: selector => [...html.walk()].find(node => node.matches(selector)) ?? null
  };
  const windowListeners = [];
  const window = {
    listeners: windowListeners,
    addEventListener: (type, listener) => windowListeners.push({ type, listener }),
    removeEventListener: (type, listener) => {
      const index = windowListeners.findIndex(item => item.type === type && item.listener === listener);
      if (index >= 0) windowListeners.splice(index, 1);
    }
  };
  vm.runInNewContext(source, { window, document, navigator, performance: { now: () => 0 } });
  const calls = [];
  const callbacks = { invokeMethodAsync: (name, ...args) => { calls.push({ name, args }); return Promise.resolve(); } };
  const keydown = (key, target = document.activeElement) => {
    for (const item of listeners.filter(entry => entry.type === 'keydown' && entry.capture)) item.listener({ key, target, isComposing: false });
  };
  return { window, document, listeners, calls, callbacks, keydown, header, main, app, script, frame, form, host, restore, already };
}

const inert = element => element.hasAttribute('inert');

test('Maximise makes everything outside the explorer frame inert, and Restore clears only what it set', () => {
  const { window, callbacks, header, main, app, script, frame, already } = page();

  window.graphExplorer.setMaximised(true, callbacks);

  assert.equal(inert(header), true);
  assert.equal(inert(already), true);
  for (const element of [frame, main, app, script]) assert.equal(inert(element), false);

  window.graphExplorer.setMaximised(false);

  assert.equal(inert(header), false);
  // It was inert before Maximise, so it stays inert.
  assert.equal(inert(already), true);
});

test('Escape anywhere in the document calls .NET while maximised, and no other key does', () => {
  const { window, document, calls, callbacks, keydown, listeners, restore } = page();
  window.graphExplorer.setMaximised(true, callbacks);
  document.activeElement = restore;

  keydown('a');
  keydown('Enter');
  keydown('Escape');
  // After a click on blank frame space, or once the focused control is removed, focus is on the body.
  document.activeElement = document.body;
  keydown('Escape', document.body);

  assert.deepEqual(calls.map(call => call.name), ['EscapePressed', 'EscapePressed']);
  assert.deepEqual({ ...calls[0].args[0] }, { moveArmed: false, dialogOpen: false, formFocused: false, pickerOpen: false });

  window.graphExplorer.setMaximised(false);
  keydown('Escape');
  assert.equal(calls.length, 2);
  // Only the page script's own Enter listener remains.
  assert.equal(listeners.filter(item => item.type === 'keydown').length, 1);
});

test('Maximising twice registers one listener', () => {
  const { window, callbacks, calls, keydown } = page();
  window.graphExplorer.setMaximised(true, callbacks);
  window.graphExplorer.setMaximised(true, callbacks);

  keydown('Escape');

  assert.equal(calls.length, 1);
});

test('Escape context: a form blocks only while focus is inside it, and an armed Move, an open dialog and an open picker are reported', () => {
  const { window, document, form, frame, host, restore } = page();
  const context = target => ({ ...window.graphExplorer.escapeContext({ key: 'Escape', target }, document) });

  document.activeElement = restore;
  assert.deepEqual(context(restore), { moveArmed: false, dialogOpen: false, formFocused: false, pickerOpen: false });

  document.activeElement = form.children[0];
  assert.equal(context(form.children[0]).formFocused, true);

  document.activeElement = host;
  host.setAttribute('data-graph-move-armed', 'true');
  assert.equal(context(host).moveArmed, true);
  assert.equal(context(restore).moveArmed, false);

  frame.append(new Element('dialog', { open: '' }));
  assert.equal(context(restore).dialogOpen, true);

  // An open view picker takes Escape before Restore does (R8, B28); a closed one does not.
  const picker = new Element('details', { 'data-view-picker': '' });
  frame.children[0].append(picker);
  assert.equal(context(restore).pickerOpen, false);
  picker.setAttribute('open', '');
  assert.equal(context(restore).pickerOpen, true);
});

test('Arrangement dialogs open modally and close once, and a closed dialog is left alone', () => {
  const { window } = page();
  const calls = [];
  const dialog = {
    open: false,
    listeners: [],
    hasAttribute: () => false,
    addEventListener(type, listener) { this.listeners.push({ type, listener }); },
    showModal() { calls.push('showModal'); this.open = true; },
    close() { calls.push('close'); this.open = false; }
  };

  window.graphExplorer.showDialog(dialog);
  window.graphExplorer.showDialog(dialog);
  window.graphExplorer.closeDialog(dialog);
  window.graphExplorer.closeDialog(dialog);
  window.graphExplorer.showDialog(null);
  window.graphExplorer.closeDialog(null);

  assert.deepEqual(calls, ['showModal', 'close']);
});

test('Copy link writes the text to the clipboard, and a refused clipboard rejects', async () => {
  const written = [];
  const { window } = page({ navigator: { clipboard: { writeText: text => { written.push(text); return Promise.resolve(); } } } });

  await window.graphExplorer.copyText('https://workspace.test/graph/arrangement/1');

  assert.deepEqual(written, ['https://workspace.test/graph/arrangement/1']);
  const refused = page({ navigator: { clipboard: { writeText: () => Promise.reject(new Error('NotAllowedError')) } } });
  await assert.rejects(() => refused.window.graphExplorer.copyText('x'), /NotAllowedError/);
});

test('Escape is refused while an arrangement dialog waits for its request, and allowed otherwise', () => {
  const { window } = page();
  const attributes = new Set();
  const listeners = [];
  const dialog = {
    open: false,
    hasAttribute: name => attributes.has(name),
    addEventListener: (type, listener) => listeners.push({ type, listener }),
    showModal() { this.open = true; },
    close() { this.open = false; }
  };
  const cancel = () => {
    const event = { defaultPrevented: false, preventDefault() { this.defaultPrevented = true; } };
    for (const item of listeners.filter(entry => entry.type === 'cancel')) item.listener(event);
    return event.defaultPrevented;
  };

  window.graphExplorer.showDialog(dialog);
  window.graphExplorer.closeDialog(dialog);
  window.graphExplorer.showDialog(dialog);

  // Showing the same dialog again does not add a second listener.
  assert.equal(listeners.length, 1);
  assert.equal(cancel(), false);
  attributes.add('data-arrangement-busy');
  assert.equal(cancel(), true);
  attributes.delete('data-arrangement-busy');
  assert.equal(cancel(), false);
});

test('Unsaved changes guard leaving the page once, and the guard goes when they are saved or discarded', () => {
  const { window } = page();
  const unload = () => {
    const event = { defaultPrevented: false, returnValue: undefined, preventDefault() { this.defaultPrevented = true; } };
    for (const item of window.listeners.filter(entry => entry.type === 'beforeunload')) item.listener(event);
    return event;
  };

  assert.equal(unload().defaultPrevented, false);
  window.graphExplorer.guardUnload(true);
  window.graphExplorer.guardUnload(true);

  assert.equal(window.listeners.filter(item => item.type === 'beforeunload').length, 1);
  const asked = unload();
  assert.equal(asked.defaultPrevented, true);
  // Older browsers ask only when returnValue is set.
  assert.equal(asked.returnValue, '');

  window.graphExplorer.guardUnload(false);
  window.graphExplorer.guardUnload(false);
  assert.equal(window.listeners.filter(item => item.type === 'beforeunload').length, 0);
  assert.equal(unload().defaultPrevented, false);
});
