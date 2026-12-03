import 'package:fixo/router/app_router.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';

import '../helpers/api_helper.dart';
import '../helpers/demo_helper.dart';
import '../helpers/manifest_helper.dart';
import 'api_scenes.dart';

Future<void> homeownerViewChat(WidgetTester tester, int jobId) async {
  appRouter.go('/chat/$jobId');
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 350, scrollBack: false);
}

Future<void> tradieChatReply(
  WidgetTester tester,
  ManifestData manifest,
  int jobId, {
  String homeownerMessage =
      'Hi! The tap is under the sink — spare key is with the neighbour.',
  String tradieReply = 'Thanks, on it now!',
}) async {
  appRouter.go('/chat/$jobId');
  await Demo.beat(tester);
  await ApiHelper.sendMessage(
    jobId,
    await homeownerToken(manifest),
    homeownerMessage,
  );
  await Demo.beat(tester, 2);
  await Demo.scrollScreen(tester, pixels: 300, scrollBack: false);
  final composer = find.byType(TextField);
  if (composer.evaluate().isNotEmpty) {
    await Demo.type(tester, composer.last, tradieReply);
    final send = find.byKey(const Key('send_message_button'));
    if (send.evaluate().isNotEmpty) {
      await tester.tap(send.first);
    } else {
      await tester.testTextInput.receiveAction(TextInputAction.send);
    }
    await Demo.beat(tester, 2);
  }
}
