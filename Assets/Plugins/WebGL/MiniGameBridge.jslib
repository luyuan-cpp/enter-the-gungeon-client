mergeInto(LibraryManager.library, {
  $LCBridgeState: {
    socket: null,
    kind: 'browser',
    targetObj: ''
  },

  LC_WS_Connect: function (urlPtr, gameObjectPtr) {
    var url = UTF8ToString(urlPtr);
    var goName = UTF8ToString(gameObjectPtr);
    LCBridgeState.targetObj = goName;

    if (LCBridgeState.socket) {
      try { LCBridgeState.socket.close(); } catch (e) {}
      LCBridgeState.socket = null;
    }

    var mini = (typeof wx !== 'undefined' && wx.connectSocket) ? wx
             : (typeof tt !== 'undefined' && tt.connectSocket) ? tt
             : (typeof qq !== 'undefined' && qq.connectSocket) ? qq
             : (typeof my !== 'undefined' && my.connectSocket) ? my
             : null;

    if (mini) {
      LCBridgeState.kind = 'minigame';
      var task = mini.connectSocket({ url: url });
      LCBridgeState.socket = task;
      task.onOpen(function () { SendMessage(goName, 'OnWebGLSocketOpen', ''); });
      task.onMessage(function (res) {
        if (res && typeof res.data === 'string') {
          SendMessage(goName, 'OnWebGLSocketMessage', res.data);
        }
      });
      task.onClose(function () { SendMessage(goName, 'OnWebGLSocketClose', 'closed'); });
      task.onError(function (err) { SendMessage(goName, 'OnWebGLSocketError', (err && err.errMsg) ? err.errMsg : 'socket_error'); });
      return 1;
    }

    if (typeof WebSocket !== 'undefined') {
      LCBridgeState.kind = 'browser';
      var ws = new WebSocket(url);
      LCBridgeState.socket = ws;
      ws.onopen = function () { SendMessage(goName, 'OnWebGLSocketOpen', ''); };
      ws.onmessage = function (ev) {
        if (typeof ev.data === 'string') {
          SendMessage(goName, 'OnWebGLSocketMessage', ev.data);
        }
      };
      ws.onclose = function () { SendMessage(goName, 'OnWebGLSocketClose', 'closed'); };
      ws.onerror = function () { SendMessage(goName, 'OnWebGLSocketError', 'ws_error'); };
      return 1;
    }

    SendMessage(goName, 'OnWebGLSocketError', 'websocket_unsupported');
    return 0;
  },

  LC_WS_Send: function (msgPtr) {
    if (!LCBridgeState.socket) return 0;
    var msg = UTF8ToString(msgPtr);
    try {
      if (LCBridgeState.kind === 'minigame') {
        LCBridgeState.socket.send({ data: msg });
      } else if (LCBridgeState.socket.readyState === 1) {
        LCBridgeState.socket.send(msg);
      }
      return 1;
    } catch (e) {
      return 0;
    }
  },

  LC_WS_Close: function () {
    if (!LCBridgeState.socket) return;
    try { LCBridgeState.socket.close(); } catch (e) {}
    LCBridgeState.socket = null;
  },

  LC_GetMiniGameCapsuleTopMargin: function () {
    try {
      var host = (typeof wx !== 'undefined' && wx.getMenuButtonBoundingClientRect) ? wx
               : (typeof tt !== 'undefined' && tt.getMenuButtonBoundingClientRect) ? tt
               : (typeof qq !== 'undefined' && qq.getMenuButtonBoundingClientRect) ? qq
               : null;
      if (host) {
        var rect = host.getMenuButtonBoundingClientRect();
        if (rect && rect.bottom) return Math.ceil(rect.bottom + 8);
      }
    } catch (e) {}
    return 0;
  },

  LC_ShareInvite: function (titlePtr, queryPtr) {
    var title = UTF8ToString(titlePtr);
    var query = UTF8ToString(queryPtr);
    var host = (typeof wx !== 'undefined' && wx.shareAppMessage) ? wx
             : (typeof tt !== 'undefined' && tt.shareAppMessage) ? tt
             : null;
    if (host) {
      host.shareAppMessage({ title: title, query: query });
      return 1;
    }
    if (typeof navigator !== 'undefined' && navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(title + ' ' + query);
      return 1;
    }
    return 0;
  }
});
