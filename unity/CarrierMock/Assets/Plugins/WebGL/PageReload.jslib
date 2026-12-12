// PlayerPrefs の書き込み（IndexedDB・非同期）が読み直しに負けると、最初から遊ぶで消した予告の既読が残るので、同期を待ってから読み直す（待ちは 1.5 秒まで）
mergeInto(LibraryManager.library, {
  CarrierPageReload__deps: ['$FS'],
  CarrierPageReload: function () {
    var done = false;
    function go() { if (!done) { done = true; window.location.reload(); } }
    try { FS.syncfs(false, go); } catch (e) { go(); return; }
    setTimeout(go, 1500);
  }
});
