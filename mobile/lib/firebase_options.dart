import 'package:firebase_core/firebase_core.dart' show FirebaseOptions;
import 'package:flutter/foundation.dart'
    show defaultTargetPlatform, kIsWeb, TargetPlatform;

class DefaultFirebaseOptions {
  static FirebaseOptions get currentPlatform {
    if (kIsWeb) {
      return web;
    }
    switch (defaultTargetPlatform) {
      case TargetPlatform.android:
        return android;
      case TargetPlatform.iOS:
        return ios;
      case TargetPlatform.macOS:
        return macos;
      case TargetPlatform.windows:
        return windows;
      case TargetPlatform.linux:
        throw UnsupportedError(
          'DefaultFirebaseOptions have not been configured for linux.',
        );
      default:
        throw UnsupportedError(
          'DefaultFirebaseOptions are not supported for this platform.',
        );
    }
  }

  // TODO(firebase): The web app (API key + appId) is not registered in the
  // new Firebase project yet. Fill these from Firebase console →
  // Project settings → Your apps → Web app. `flutterfire configure` will
  // regenerate this file correctly once the web app exists.
  static const FirebaseOptions web = FirebaseOptions(
    apiKey: 'REPLACE_WITH_WEB_API_KEY',
    appId: 'REPLACE_WITH_WEB_APP_ID',
    messagingSenderId: '854493777706',
    projectId: 'tradiehunter-nz',
    authDomain: 'tradiehunter-nz.firebaseapp.com',
    storageBucket: 'tradiehunter-nz.firebasestorage.app',
  );

  static const FirebaseOptions android = FirebaseOptions(
    apiKey: 'AIzaSyCyyvslBXQe4kKvX1PMvTovdSYjI59df28',
    appId: '1:854493777706:android:b1f1c37b764407cc6c1853',
    messagingSenderId: '854493777706',
    projectId: 'tradiehunter-nz',
    storageBucket: 'tradiehunter-nz.firebasestorage.app',
  );
  static const FirebaseOptions ios = FirebaseOptions(
    apiKey: 'AIzaSyD3ogdEg7IbbWvaiVAvzrY-Q1ZGOm6Vu28',
    appId: '1:854493777706:ios:64db877ce927ed396c1853',
    messagingSenderId: '854493777706',
    projectId: 'tradiehunter-nz',
    storageBucket: 'tradiehunter-nz.firebasestorage.app',
    iosClientId: '854493777706-d2git5vudusb7lm0g9at5h4f766scg02.apps.googleusercontent.com',
    iosBundleId: 'com.tradiehunter.app',
  );
  static const FirebaseOptions macos = FirebaseOptions(
    apiKey: 'AIzaSyD3ogdEg7IbbWvaiVAvzrY-Q1ZGOm6Vu28',
    appId: '1:854493777706:ios:64db877ce927ed396c1853',
    messagingSenderId: '854493777706',
    projectId: 'tradiehunter-nz',
    storageBucket: 'tradiehunter-nz.firebasestorage.app',
    iosBundleId: 'com.tradiehunter.app',
  );

  // TODO(firebase): Web app not registered — same placeholders as `web`.
  static const FirebaseOptions windows = FirebaseOptions(
    apiKey: 'REPLACE_WITH_WEB_API_KEY',
    appId: 'REPLACE_WITH_WEB_APP_ID',
    messagingSenderId: '854493777706',
    projectId: 'tradiehunter-nz',
    authDomain: 'tradiehunter-nz.firebaseapp.com',
    storageBucket: 'tradiehunter-nz.firebasestorage.app',
  );
}
