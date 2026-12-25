extends RefCounted

# Loopback only. Keep the listener open throughout the run so the recorder can
# never reach a local OBS installation or claim a file outside the test profile.
var _server := TCPServer.new()
var _worker := Thread.new()
var _stop := Semaphore.new()
var _fixture: String

func listen(directory: String) -> bool:
    if _server.listen(4455, "127.0.0.1") != OK:
        return false
    _fixture = directory.path_join("isolated-obs-take.mp4")
    var file := FileAccess.open(_fixture, FileAccess.WRITE)
    if not file:
        _server.stop()
        return false
    # The fixture only tests protocol handling and the original file move.
    file.close()
    return _worker.start(_serve) == OK

func is_running() -> bool:
    return _worker.is_alive()

func shutdown() -> bool:
    if not _worker.is_started():
        return false
    _stop.post()
    var complete: bool = _worker.wait_to_finish()
    _server.stop()
    return complete

func _serve() -> bool:
    var peer := WebSocketPeer.new()
    var connected := false
    var greeted := false
    var step := 0
    while not _stop.try_wait():
        OS.delay_msec(2)
        if not connected:
            if not _server.is_connection_available():
                continue
            if peer.accept_stream(_server.take_connection()) != OK:
                return false
            connected = true
        peer.poll()
        if peer.get_ready_state() == WebSocketPeer.STATE_CLOSED:
            break
        if peer.get_ready_state() != WebSocketPeer.STATE_OPEN:
            continue
        if not greeted:
            # OBS greets every client before it receives a request.
            peer.send_text(JSON.stringify({"op": 0, "d": {"rpcVersion": 1}}))
            greeted = true
        if step == 3 and not FileAccess.file_exists(_fixture):
            # Complete the close handshake before the player releases the OBS client.
            peer.close(1000)
            continue
        while peer.get_available_packet_count():
            var message = JSON.parse_string(peer.get_packet().get_string_from_utf8())
            if message.op == 1 and step == 0 and message.d.rpcVersion == 1:
                peer.send_text(JSON.stringify({"op": 2, "d": {"negotiatedRpcVersion": 1}}))
            elif message.op == 6 and step in [1, 2]:
                var expected := "StartRecord" if step == 1 else "StopRecord"
                if message.d.requestType != expected:
                    return false
                var response: Dictionary = message.d
                response.requestStatus = {"result": true, "code": 100}
                if step == 2:
                    response.responseData = {"outputPath": _fixture}
                peer.send_text(JSON.stringify({"op": 7, "d": response}))
                if step == 2:
                    peer.send_text(JSON.stringify({"op": 5, "d": {
                        "eventType": "RecordStateChanged",
                        "eventData": {"outputState": "OBS_WEBSOCKET_OUTPUT_STOPPED"}}}))
            else:
                return false
            step += 1
    return step == 3
