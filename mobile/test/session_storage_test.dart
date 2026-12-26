import 'package:fixo/services/session_storage.dart';
import 'package:fixo/ui/shared/th_signed_image.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:shared_preferences/shared_preferences.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  test('a fresh install drops what the last one left behind', () async {
    SharedPreferences.setMockInitialValues({});
    FlutterSecureStorage.setMockInitialValues({'jwt_token': 'old'});

    await clearStorageAfterReinstall(appSecureStorage);

    expect(await appSecureStorage.read(key: 'jwt_token'), isNull);
  });

  test('an update from before the marker keeps the session', () async {
    SharedPreferences.setMockInitialValues({'is_first_launch': false});
    FlutterSecureStorage.setMockInitialValues({'jwt_token': 'live'});

    await clearStorageAfterReinstall(appSecureStorage);

    expect(await appSecureStorage.read(key: 'jwt_token'), 'live');
  });

  test('old preference values move to secure storage', () async {
    SharedPreferences.setMockInitialValues({addressKey: 'home'});
    FlutterSecureStorage.setMockInitialValues({});

    expect(await readMigrated(appSecureStorage, addressKey), 'home');

    final prefs = await SharedPreferences.getInstance();
    expect(prefs.containsKey(addressKey), isFalse);
    expect(await appSecureStorage.read(key: addressKey), 'home');
  });

  test('sign-out clears tokens and cached user data', () async {
    SharedPreferences.setMockInitialValues({notificationsKey: '[]'});
    FlutterSecureStorage.setMockInitialValues({
      'jwt_token': 'a',
      'refresh_token': 'b',
      addressKey: 'home',
    });

    await clearSessionData(appSecureStorage);

    expect(await appSecureStorage.readAll(), isEmpty);
    final prefs = await SharedPreferences.getInstance();
    expect(prefs.containsKey(notificationsKey), isFalse);
  });

  test('release photos must be https', () {
    expect(isAllowedMediaUrl('https://x.test/a.jpg', release: true), isTrue);
    expect(isAllowedMediaUrl('http://x.test/a.jpg', release: true), isFalse);
    expect(isAllowedMediaUrl('http://x.test/a.jpg', release: false), isTrue);
  });
}
