// Browser WebSockets for the Liveforge SDK in WebGL builds (see WebGLWebSocketConnection.cs).
// Callbacks into C# go through makeDynCall, the form Unity 6's Emscripten requires.
var LiveforgeWebSocket = {
  $lfws: { sockets: {}, next: 1, onOpen: 0, onMessage: 0, onClose: 0 },

  LiveforgeWs_Init: function (onOpen, onMessage, onClose) {
    lfws.onOpen = onOpen;
    lfws.onMessage = onMessage;
    lfws.onClose = onClose;
  },

  LiveforgeWs_Connect: function (urlPtr) {
    var id = lfws.next++;
    var socket;
    try {
      socket = new WebSocket(UTF8ToString(urlPtr));
    } catch (e) {
      setTimeout(function () { {{{ makeDynCall('vii', 'lfws.onClose') }}}(id, 1006); }, 0);
      return id;
    }

    lfws.sockets[id] = socket;
    socket.onopen = function () {
      {{{ makeDynCall('vi', 'lfws.onOpen') }}}(id);
    };
    socket.onmessage = function (event) {
      if (typeof event.data !== 'string') return; // The JSON hub protocol is text only.
      var size = lengthBytesUTF8(event.data) + 1;
      var buffer = _malloc(size);
      stringToUTF8(event.data, buffer, size);
      try {
        {{{ makeDynCall('vii', 'lfws.onMessage') }}}(id, buffer);
      } finally {
        _free(buffer);
      }
    };
    // Browsers always follow an error with a close, so close is the only failure signal needed.
    socket.onclose = function (event) {
      delete lfws.sockets[id];
      {{{ makeDynCall('vii', 'lfws.onClose') }}}(id, event.code);
    };
    return id;
  },

  LiveforgeWs_Send: function (id, messagePtr) {
    var socket = lfws.sockets[id];
    if (!socket || socket.readyState !== 1) return 0;
    socket.send(UTF8ToString(messagePtr));
    return 1;
  },

  LiveforgeWs_Close: function (id) {
    var socket = lfws.sockets[id];
    if (socket && socket.readyState < 2) socket.close(1000);
  }
};

autoAddDeps(LiveforgeWebSocket, '$lfws');
mergeInto(LibraryManager.library, LiveforgeWebSocket);
