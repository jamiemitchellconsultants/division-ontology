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
})();
