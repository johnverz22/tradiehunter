import Flutter
import UIKit

@main
@objc class AppDelegate: FlutterAppDelegate, FlutterImplicitEngineDelegate {
  private var secureChannel: FlutterMethodChannel?
  private var isSecure = false
  private var privacyCovers: [UIView] = []

  override func application(
    _ application: UIApplication,
    didFinishLaunchingWithOptions launchOptions: [UIApplication.LaunchOptionsKey: Any]?
  ) -> Bool {
    // Observed here rather than overridden in SceneDelegate, so Flutter's own
    // scene lifecycle handling is left alone.
    let center = NotificationCenter.default
    center.addObserver(
      self, selector: #selector(coverScene(_:)),
      name: UIScene.willDeactivateNotification, object: nil)
    center.addObserver(
      self, selector: #selector(uncoverScenes),
      name: UIScene.didActivateNotification, object: nil)
    return super.application(application, didFinishLaunchingWithOptions: launchOptions)
  }

  // Blurs the app-switcher preview while a payment or credential screen is up.
  @objc private func coverScene(_ notification: Notification) {
    guard isSecure, let scene = notification.object as? UIWindowScene else { return }
    for window in scene.windows where window.isKeyWindow {
      let cover = UIVisualEffectView(effect: UIBlurEffect(style: .regular))
      cover.frame = window.bounds
      cover.autoresizingMask = [.flexibleWidth, .flexibleHeight]
      window.addSubview(cover)
      privacyCovers.append(cover)
    }
  }

  @objc private func uncoverScenes() {
    privacyCovers.forEach { $0.removeFromSuperview() }
    privacyCovers.removeAll()
  }

  func didInitializeImplicitFlutterEngine(_ engineBridge: FlutterImplicitEngineBridge) {
    GeneratedPluginRegistrant.register(with: engineBridge.pluginRegistry)
    let channel = FlutterMethodChannel(
      name: "com.tradiehunter.app/secure_screen",
      binaryMessenger: engineBridge.applicationRegistrar.messenger())
    channel.setMethodCallHandler { [weak self] call, result in
      guard call.method == "setSecure" else {
        result(FlutterMethodNotImplemented)
        return
      }
      self?.isSecure = (call.arguments as? Bool) ?? false
      result(nil)
    }
    secureChannel = channel
  }
}
