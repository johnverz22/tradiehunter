import 'package:decimal/decimal.dart';

/// P13 (SPECS §15): wire models for Direct payment mode and the tradie's fee
/// statements. Money stays [Decimal] from the wire to the screen; a missing
/// amount is null, never zero.

Decimal? _dec(dynamic value) =>
    value == null ? null : Decimal.tryParse(value.toString());

DateTime? _utc(dynamic value) =>
    value is String ? DateTime.tryParse(value)?.toUtc() : null;

/// Receipt status as the API sends it.
enum DirectReceiptStage {
  submitted,
  confirmed,
  rejected,
  unknown;

  static DirectReceiptStage fromWire(String? value) => switch (value) {
    'Submitted' => DirectReceiptStage.submitted,
    'Confirmed' => DirectReceiptStage.confirmed,
    'Rejected' => DirectReceiptStage.rejected,
    _ => DirectReceiptStage.unknown,
  };
}

/// One receipt a homeowner uploaded for a Direct job.
class DirectReceipt {
  const DirectReceipt({
    required this.id,
    required this.amount,
    required this.stage,
    required this.autoConfirmed,
    this.rejectReason,
    this.submittedAtUtc,
    this.reviewedAtUtc,
    this.autoConfirmAtUtc,
    this.receiptUrl,
  });

  final int id;
  final Decimal amount;
  final DirectReceiptStage stage;
  final bool autoConfirmed;
  final String? rejectReason;
  final DateTime? submittedAtUtc;
  final DateTime? reviewedAtUtc;

  /// When a Submitted receipt will be confirmed on its own. Null once reviewed.
  final DateTime? autoConfirmAtUtc;

  /// Short-lived link to the image.
  final String? receiptUrl;

  bool get isSubmitted => stage == DirectReceiptStage.submitted;
  bool get isRejected => stage == DirectReceiptStage.rejected;
  bool get isConfirmed => stage == DirectReceiptStage.confirmed;

  /// Null when the payload has no usable id or amount.
  static DirectReceipt? tryFromJson(Map<String, dynamic> json) {
    final id = (json['id'] as num?)?.toInt();
    final amount = _dec(json['amount']);
    if (id == null || amount == null) return null;
    return DirectReceipt(
      id: id,
      amount: amount,
      stage: DirectReceiptStage.fromWire(json['status'] as String?),
      autoConfirmed: json['autoConfirmed'] == true,
      rejectReason: json['rejectReason'] as String?,
      submittedAtUtc: _utc(json['submittedAtUtc']),
      reviewedAtUtc: _utc(json['reviewedAtUtc']),
      autoConfirmAtUtc: _utc(json['autoConfirmAtUtc']),
      receiptUrl: json['receiptUrl'] as String?,
    );
  }
}

/// The tradie's pay-to details. Only the job's homeowner receives them, and
/// only while money is owed.
class DirectPayTo {
  const DirectPayTo({
    required this.accountName,
    required this.accountNumber,
    required this.reference,
  });

  final String accountName;
  final String accountNumber;

  /// What to quote on the transfer so the tradie can match the bank line.
  final String reference;

  bool get isAvailable =>
      accountName.trim().isNotEmpty && accountNumber.trim().isNotEmpty;

  static DirectPayTo? tryFromJson(dynamic json) {
    if (json is! Map) return null;
    return DirectPayTo(
      accountName: '${json['accountName'] ?? ''}',
      accountNumber: '${json['accountNumber'] ?? ''}',
      reference: '${json['reference'] ?? ''}',
    );
  }
}

/// `GET /api/jobs/{id}/direct-payment` and the replies of the receipt actions.
class DirectPaymentSummary {
  const DirectPaymentSummary({
    required this.jobId,
    required this.jobStatus,
    required this.currency,
    required this.amountDue,
    required this.finalAmount,
    required this.homeownerFee,
    required this.feeWaived,
    required this.confirmedTotal,
    required this.submittedTotal,
    required this.remainingToSubmit,
    required this.rejectionCount,
    required this.canSubmitReceipt,
    required this.canEscalate,
    required this.suggestEscalation,
    required this.disputeOpen,
    required this.receipts,
    this.payTo,
    this.reference = '',
  });

  final String jobId;
  final String jobStatus;
  final String currency;
  final Decimal amountDue;
  final Decimal finalAmount;
  final Decimal homeownerFee;
  final bool feeWaived;
  final Decimal confirmedTotal;
  final Decimal submittedTotal;

  /// The most a new receipt may declare.
  final Decimal remainingToSubmit;
  final int rejectionCount;
  final bool canSubmitReceipt;
  final bool canEscalate;

  /// True after two rejections: put "Escalate to staff" up front.
  final bool suggestEscalation;
  final bool disputeOpen;
  final DirectPayTo? payTo;

  /// The transfer reference for this job. Empty from older servers.
  final String reference;
  final List<DirectReceipt> receipts;

  /// What is still owed once confirmed receipts are taken off. Pending
  /// (Submitted) receipts do not count until the tradie confirms them.
  Decimal get balance {
    final left = amountDue - confirmedTotal;
    return left < Decimal.zero ? Decimal.zero : left;
  }

  List<DirectReceipt> get pending =>
      receipts.where((r) => r.isSubmitted).toList();

  /// Null when the payload is missing the figures the screen is built on:
  /// missing data is unavailable, not zero.
  static DirectPaymentSummary? tryFromJson(Map<String, dynamic> json) {
    final amountDue = _dec(json['amountDue']);
    final finalAmount = _dec(json['finalAmount']);
    if (amountDue == null || finalAmount == null) return null;
    final receipts = <DirectReceipt>[
      for (final r in (json['receipts'] as List?) ?? const [])
        if (r is Map<String, dynamic>) ?DirectReceipt.tryFromJson(r),
    ];
    return DirectPaymentSummary(
      jobId: '${json['jobId'] ?? ''}',
      jobStatus: '${json['jobStatus'] ?? ''}',
      currency: '${json['currency'] ?? 'NZD'}',
      amountDue: amountDue,
      finalAmount: finalAmount,
      homeownerFee: _dec(json['homeownerFee']) ?? Decimal.zero,
      feeWaived: json['feeWaived'] == true,
      confirmedTotal: _dec(json['confirmedTotal']) ?? Decimal.zero,
      submittedTotal: _dec(json['submittedTotal']) ?? Decimal.zero,
      remainingToSubmit: _dec(json['remainingToSubmit']) ?? Decimal.zero,
      rejectionCount: (json['rejectionCount'] as num?)?.toInt() ?? 0,
      canSubmitReceipt: json['canSubmitReceipt'] == true,
      canEscalate: json['canEscalate'] == true,
      suggestEscalation: json['suggestEscalation'] == true,
      disputeOpen: json['disputeOpen'] == true,
      payTo: DirectPayTo.tryFromJson(json['payTo']),
      reference: '${json['reference'] ?? ''}',
      receipts: receipts,
    );
  }
}

/// Statement status as the API sends it.
enum FeeStatementStage {
  issued,
  submitted,
  settled,
  overdue,
  unknown;

  static FeeStatementStage fromWire(String? value) => switch (value) {
    'Issued' => FeeStatementStage.issued,
    'Submitted' => FeeStatementStage.submitted,
    'Settled' => FeeStatementStage.settled,
    'Overdue' => FeeStatementStage.overdue,
    _ => FeeStatementStage.unknown,
  };
}

/// One weekly fee statement in a list.
class FeeStatementSummary {
  const FeeStatementSummary({
    required this.id,
    required this.currency,
    required this.periodStartUtc,
    required this.periodEndUtc,
    required this.dueAtUtc,
    required this.stage,
    required this.jobCount,
    required this.totalDue,
    required this.creditApplied,
    required this.netDue,
    required this.amountVerified,
    required this.balance,
    required this.pendingReceiptCount,
  });

  final int id;
  final String currency;
  final DateTime periodStartUtc;
  final DateTime periodEndUtc;
  final DateTime dueAtUtc;
  final FeeStatementStage stage;
  final int jobCount;
  final Decimal totalDue;
  final Decimal creditApplied;

  /// `totalDue` less `creditApplied`: what has to be paid.
  final Decimal netDue;
  final Decimal amountVerified;

  /// `netDue` less `amountVerified`, never negative.
  final Decimal balance;
  final int pendingReceiptCount;

  /// Past its due date with money left. Worked out from the date and the
  /// balance, as the server does, so it does not wait for a status sweep.
  bool isPastDue([DateTime? now]) =>
      balance > Decimal.zero &&
      (now ?? DateTime.now()).toUtc().isAfter(dueAtUtc);

  static FeeStatementSummary? tryFromJson(Map<String, dynamic> json) {
    final id = (json['id'] as num?)?.toInt();
    final period0 = _utc(json['periodStartUtc']);
    final period1 = _utc(json['periodEndUtc']);
    final due = _utc(json['dueAtUtc']);
    final totalDue = _dec(json['totalDue']);
    final netDue = _dec(json['netDue']);
    final balance = _dec(json['balance']);
    if (id == null ||
        period0 == null ||
        period1 == null ||
        due == null ||
        totalDue == null ||
        netDue == null ||
        balance == null) {
      return null;
    }
    return FeeStatementSummary(
      id: id,
      currency: '${json['currency'] ?? 'NZD'}',
      periodStartUtc: period0,
      periodEndUtc: period1,
      dueAtUtc: due,
      stage: FeeStatementStage.fromWire(json['status'] as String?),
      jobCount: (json['jobCount'] as num?)?.toInt() ?? 0,
      totalDue: totalDue,
      creditApplied: _dec(json['creditApplied']) ?? Decimal.zero,
      netDue: netDue,
      amountVerified: _dec(json['amountVerified']) ?? Decimal.zero,
      balance: balance,
      pendingReceiptCount: (json['pendingReceiptCount'] as num?)?.toInt() ?? 0,
    );
  }
}

/// Where a tradie sends fees. Null when staff have not filled it in.
class FeeAccount {
  const FeeAccount({required this.accountName, required this.accountNumber});

  final String accountName;
  final String accountNumber;

  static FeeAccount? tryFromJson(dynamic json) {
    if (json is! Map) return null;
    final name = '${json['accountName'] ?? ''}'.trim();
    final number = '${json['accountNumber'] ?? ''}'.trim();
    if (name.isEmpty || number.isEmpty) return null;
    return FeeAccount(accountName: name, accountNumber: number);
  }
}

/// `GET /api/tradie/fees`.
class TradieFees {
  const TradieFees({
    required this.currency,
    required this.accruedAmount,
    required this.accruedJobCount,
    required this.creditAvailable,
    required this.frozen,
    required this.overdueStatementCount,
    required this.contactSupport,
    required this.statements,
    this.feeAccount,
  });

  final String currency;

  /// Fees on completed Direct jobs not yet on a statement.
  final Decimal accruedAmount;
  final int accruedJobCount;

  /// Over-payment credit that comes off the next statement.
  final Decimal creditAvailable;

  /// True while a statement is overdue: no new work until it is paid.
  final bool frozen;
  final int overdueStatementCount;

  /// No fee account is configured: show a "contact support" state.
  final bool contactSupport;
  final FeeAccount? feeAccount;
  final List<FeeStatementSummary> statements;

  static TradieFees? tryFromJson(Map<String, dynamic> json) {
    final accrued = _dec(json['accruedAmount']);
    if (accrued == null) return null;
    return TradieFees(
      currency: '${json['currency'] ?? 'NZD'}',
      accruedAmount: accrued,
      accruedJobCount: (json['accruedJobCount'] as num?)?.toInt() ?? 0,
      creditAvailable: _dec(json['creditAvailable']) ?? Decimal.zero,
      frozen: json['frozen'] == true,
      overdueStatementCount:
          (json['overdueStatementCount'] as num?)?.toInt() ?? 0,
      contactSupport: json['contactSupport'] == true,
      feeAccount: FeeAccount.tryFromJson(json['feeAccount']),
      statements: <FeeStatementSummary>[
        for (final s in (json['statements'] as List?) ?? const [])
          if (s is Map<String, dynamic>) ?FeeStatementSummary.tryFromJson(s),
      ],
    );
  }
}

/// One completed job on a statement.
class FeeStatementEntry {
  const FeeStatementEntry({
    required this.jobId,
    required this.jobTitle,
    required this.completedAtUtc,
    required this.labourBase,
    required this.platformOwed,
  });

  final int jobId;
  final String jobTitle;
  final DateTime? completedAtUtc;
  final Decimal labourBase;

  /// What the entry adds to the statement; zero when waived.
  final Decimal platformOwed;

  static FeeStatementEntry? tryFromJson(Map<String, dynamic> json) {
    final jobId = (json['jobId'] as num?)?.toInt();
    final base = _dec(json['labourBase']);
    final owed = _dec(json['platformOwed']);
    if (jobId == null || base == null || owed == null) return null;
    return FeeStatementEntry(
      jobId: jobId,
      jobTitle: '${json['jobTitle'] ?? ''}',
      completedAtUtc: _utc(json['completedAtUtc']),
      labourBase: base,
      platformOwed: owed,
    );
  }
}

/// A receipt the tradie uploaded for a statement.
class FeeStatementReceipt {
  const FeeStatementReceipt({
    required this.id,
    required this.declaredAmount,
    required this.status,
    this.verifiedAmount,
    this.rejectReason,
    this.submittedAtUtc,
  });

  final int id;
  final Decimal declaredAmount;

  /// Submitted, Verified or Rejected, as sent.
  final String status;

  /// What staff saw arrive. Null until verified.
  final Decimal? verifiedAmount;
  final String? rejectReason;
  final DateTime? submittedAtUtc;

  bool get isRejected => status == 'Rejected';
  bool get isVerified => status == 'Verified';

  static FeeStatementReceipt? tryFromJson(Map<String, dynamic> json) {
    final id = (json['id'] as num?)?.toInt();
    final declared = _dec(json['declaredAmount']);
    if (id == null || declared == null) return null;
    return FeeStatementReceipt(
      id: id,
      declaredAmount: declared,
      status: '${json['status'] ?? ''}',
      verifiedAmount: _dec(json['verifiedAmount']),
      rejectReason: json['rejectReason'] as String?,
      submittedAtUtc: _utc(json['submittedAtUtc']),
    );
  }
}

/// How to pay one statement.
class FeePayTo {
  const FeePayTo({
    required this.accountName,
    required this.accountNumber,
    required this.reference,
  });

  final String accountName;
  final String accountNumber;
  final String reference;

  static FeePayTo? tryFromJson(dynamic json) {
    if (json is! Map) return null;
    final name = '${json['accountName'] ?? ''}'.trim();
    final number = '${json['accountNumber'] ?? ''}'.trim();
    if (name.isEmpty || number.isEmpty) return null;
    return FeePayTo(
      accountName: name,
      accountNumber: number,
      reference: '${json['reference'] ?? ''}',
    );
  }
}

/// `GET /api/tradie/fees/statements/{id}`.
class FeeStatementDetail {
  const FeeStatementDetail({
    required this.summary,
    required this.canSubmitReceipt,
    required this.contactSupport,
    required this.entries,
    required this.receipts,
    this.payTo,
  });

  final FeeStatementSummary summary;
  final bool canSubmitReceipt;
  final bool contactSupport;
  final FeePayTo? payTo;
  final List<FeeStatementEntry> entries;
  final List<FeeStatementReceipt> receipts;

  static FeeStatementDetail? tryFromJson(Map<String, dynamic> json) {
    final summary = FeeStatementSummary.tryFromJson(json);
    if (summary == null) return null;
    return FeeStatementDetail(
      summary: summary,
      canSubmitReceipt: json['canSubmitReceipt'] == true,
      contactSupport: json['contactSupport'] == true,
      payTo: FeePayTo.tryFromJson(json['payTo']),
      entries: <FeeStatementEntry>[
        for (final e in (json['entries'] as List?) ?? const [])
          if (e is Map<String, dynamic>) ?FeeStatementEntry.tryFromJson(e),
      ],
      receipts: <FeeStatementReceipt>[
        for (final r in (json['receipts'] as List?) ?? const [])
          if (r is Map<String, dynamic>) ?FeeStatementReceipt.tryFromJson(r),
      ],
    );
  }
}
