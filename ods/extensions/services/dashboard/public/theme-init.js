// Prevent a flash of the wrong theme: runs synchronously in <head>, before
// React and before first paint. Kept as a same-origin file because the
// dashboard CSP (script-src 'self' ...) blocks inline scripts.
document.documentElement.setAttribute('data-theme', 'ods');
// The saved accent, checked against the ids in src/lib/accent.js.
try {
  var accent = JSON.parse(localStorage.getItem('ods-accent'));
  if (['sky', 'violet', 'mint', 'amber', 'rose', 'graphite'].indexOf(accent) !== -1) {
    document.documentElement.setAttribute('data-accent', accent);
  }
} catch { /* Storage blocked or damaged: the default accent applies. */ }
