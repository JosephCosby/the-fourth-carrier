// 目安箱を新しいタブで開く（FeedbackForm.cs・20261201-68b336e4）。Unity は押しを次の描画で処理するので、そこで window.open するとスマホのブラウザがポップアップとして止める。
// 押し始めで URL を預け、指を離したブラウザのイベントの中で開く。離しを取り逃したときは押しの処理（Flush）で開く
mergeInto(LibraryManager.library, {
  FeedbackOpen_Arm: function (ptr) {
    var url = UTF8ToString(ptr);
    window.__feedbackUrl = url;
    var fire = function () {
      document.removeEventListener('pointerup', fire, true);
      document.removeEventListener('touchend', fire, true);
      var u = window.__feedbackUrl;
      window.__feedbackUrl = null;
      if (u) window.open(u, '_blank', 'noopener');
    };
    document.addEventListener('pointerup', fire, true);
    document.addEventListener('touchend', fire, true);
  },
  FeedbackOpen_Flush: function () {
    var u = window.__feedbackUrl;
    window.__feedbackUrl = null;
    if (u) window.open(u, '_blank', 'noopener');
  }
});
