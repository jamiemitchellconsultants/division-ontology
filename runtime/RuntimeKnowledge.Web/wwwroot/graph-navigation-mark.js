(function () {
  var staleMs = 10000;
  var pending = null;
  var first = true;
  function remember(anchor, at) {
    if (anchor && /\/graph\//.test(anchor.pathname)) pending = { url: anchor.href, at: at };
  }
  document.addEventListener('click', function (event) {
    remember(event.target.closest && event.target.closest('a[href]'), event.timeStamp);
  }, true);
  document.addEventListener('keydown', function (event) {
    if (event.key === 'Enter') remember(document.activeElement && document.activeElement.closest && document.activeElement.closest('a[href]'), event.timeStamp);
  }, true);
  window.__graphNavigation = {
    take: function (url) {
      var mark = pending;
      pending = null;
      var wasFirst = first;
      first = false;
      if (mark && mark.url === url && performance.now() - mark.at < staleMs) return mark.at;
      return wasFirst ? 0 : null;
    }
  };
  // The facts that decide whether Escape restores a maximised graph, read as the key goes down, before the diagram
  // handles it: an armed Move takes Escape first (R8), an open dialog keeps it, and so does a form holding focus. An open
  // view picker takes it too, read before the picker closes itself, so one Escape never both closes it and restores.
  function escapeContext(event, doc) {
    var target = event.target, active = doc.activeElement;
    return {
      moveArmed: !!(target && target.closest && target.closest('[data-graph-move-armed]')),
      dialogOpen: !!doc.querySelector('.graph-explorer dialog[open]'),
      formFocused: !!(active && active.closest && active.closest('.graph-explorer form')),
      pickerOpen: !!doc.querySelector('.graph-explorer details[data-view-picker][open]')
    };
  }
  // Every element beside the frame or one of its ancestors, up to the body, that is not already inert.
  function outside(frame, body) {
    var found = [];
    for (var node = frame; node && node !== body && node.parentElement; node = node.parentElement) {
      var siblings = node.parentElement.children;
      for (var i = 0; i < siblings.length; i++) {
        var sibling = siblings[i];
        if (sibling !== node && !sibling.hasAttribute('inert') && !/^(SCRIPT|STYLE|LINK|TEMPLATE)$/.test(sibling.tagName)) found.push(sibling);
      }
    }
    return found;
  }
  var frameState = null;
  var unloadGuard = null;
  // The explorer's Maximise frame (B25-B27, Q5): the page scroll to return to and, while maximised, an inert page
  // behind the frame and a document-level Escape that reaches .NET wherever focus is, even on blank frame space.
  window.graphExplorer = {
    scrollY: function () { return window.scrollY; },
    scrollTo: function (y) { window.scrollTo(0, y); },
    escapeContext: escapeContext,
    // The arrangement dialogs (B8-B10) are native modal dialogs: Escape closes one, and while one is open the Maximise
    // Escape above leaves it alone. While its request runs (data-arrangement-busy), Escape is refused, so the result is
    // still shown in the dialog that asked for it (R19).
    showDialog: function (dialog) {
      if (!dialog) return;
      if (!dialog.__arrangementCancel) {
        dialog.__arrangementCancel = function (event) {
          if (dialog.hasAttribute('data-arrangement-busy')) event.preventDefault();
        };
        dialog.addEventListener('cancel', dialog.__arrangementCancel);
      }
      if (!dialog.open) dialog.showModal();
    },
    closeDialog: function (dialog) { if (dialog && dialog.open) dialog.close(); },
    // B15: while the layout has unsaved changes, leaving or reloading the page asks first, as far as the browser lets a
    // page ask. Leaving within the app is asked about by the explorer itself.
    guardUnload: function (on) {
      if (on && !unloadGuard) {
        unloadGuard = function (event) {
          event.preventDefault();
          event.returnValue = '';
        };
        window.addEventListener('beforeunload', unloadGuard);
      } else if (!on && unloadGuard) {
        window.removeEventListener('beforeunload', unloadGuard);
        unloadGuard = null;
      }
    },
    // Copy link (B12). A browser without clipboard access rejects, and .NET then shows the link instead.
    copyText: function (text) { return navigator.clipboard.writeText(text); },
    setMaximised: function (on, callbacks) {
      if (frameState) {
        document.removeEventListener('keydown', frameState.listener, true);
        frameState.inert.forEach(function (element) { element.removeAttribute('inert'); });
        frameState = null;
      }
      var frame = on && document.querySelector('.graph-explorer');
      if (!frame) return;
      var listener = function (event) {
        if (event.key === 'Escape' && !event.isComposing) callbacks.invokeMethodAsync('EscapePressed', escapeContext(event, document));
      };
      var inert = outside(frame, document.body);
      inert.forEach(function (element) { element.setAttribute('inert', ''); });
      // Capture, so the context is read before the diagram's own Escape handler disarms a Move.
      document.addEventListener('keydown', listener, true);
      frameState = { listener: listener, inert: inert };
    }
  };
})();
