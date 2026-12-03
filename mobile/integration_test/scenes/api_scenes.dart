import '../helpers/api_helper.dart';
import '../helpers/auth_helper.dart';
import '../helpers/manifest_helper.dart';

Future<String> homeownerToken(ManifestData m) =>
    ApiHelper.getToken(m.homeownerEmail, m.homeownerPassword);

Future<String> tradieToken(ManifestData m) =>
    ApiHelper.getToken(m.tradieEmail, m.tradiePassword);

/// Direct request (`POST /jobs/{id}/request`) to the manifest tradie.
Future<Map<String, dynamic>> requestManifestTradie(
  ManifestData manifest,
  int jobId,
  String homeowner,
) async {
  final job = await ApiHelper.getJob(jobId, homeowner);
  final flow = (job['flowVersion'] as num?)?.toInt() ?? 1;
  if (flow < 2) {
    throw StateError(
      'direct requests need a v2 job (job $jobId is flow $flow) — the flow '
      'runs on the persona fabric, which targets the v2 stack',
    );
  }
  final tradieId =
      (await ApiHelper.getMyProfile(await tradieToken(manifest)))['id']
          as String;
  return ApiHelper.requestTradie(jobId, tradieId, homeowner);
}

/// Creates a v2 job in `Booked` state on the manifest personas via real API routes.
Future<int> bookedJob(ManifestData manifest, {required String tag}) async {
  final homeowner = await homeownerToken(manifest);
  final tradie = await tradieToken(manifest);
  final jobId = await ApiHelper.createJob(
    homeowner,
    title: 'Demo — $tag ${DateTime.now().millisecondsSinceEpoch}',
    hours: 2,
  );
  final offer = await requestManifestTradie(manifest, jobId, homeowner);
  await ApiHelper.respondToOffer(jobId, offer['id'] as int, 'Accepted', tradie);
  await pollUntil(
    () async => await ApiHelper.getJobStatus(jobId, homeowner) == 'Booked',
    timeout: const Duration(seconds: 45),
    interval: const Duration(seconds: 2),
  );
  return jobId;
}
