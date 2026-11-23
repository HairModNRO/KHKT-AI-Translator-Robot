import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:translator/live/live_events.dart';
import 'package:translator/screens/live_screen.dart';

import 'helpers.dart';

void main() {
  testWidgets('shows connection, robot state and new utterances', (tester) async {
    final fake = FakeConnector();
    final live = LiveEvents(testConnection, connector: fake.call);
    await tester.pumpWidget(MaterialApp(home: Scaffold(body: LiveScreen(live: live))));
    expect(find.text('Đang kết nối máy chủ…'), findsOneWidget);
    expect(find.text('Chưa có câu nào, hãy nói với robot.'), findsOneWidget);

    live.start();
    await tester.pump();
    await tester.pump();
    expect(find.text('Robot ngoại tuyến'), findsOneWidget);

    fake.controllers.single.add(jsonEncode({'type': 'state', 'robot': 'robot-01', 'online': true, 'state': 'speaking', 'fw': '1', 'boot': 'b'}));
    fake.controllers.single.add(jsonEncode({'type': 'utterance', ...utteranceJson(src: 'Xin chào', tgt: 'Hello')}));
    await tester.pump();
    await tester.pump();
    expect(find.text('Robot đang nói'), findsOneWidget);
    expect(find.text('Xin chào'), findsOneWidget);
    expect(find.text('Hello'), findsOneWidget);
    live.dispose();
  });
}
