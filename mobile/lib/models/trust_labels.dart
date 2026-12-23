/// P14 (M7.2): a badge says how the item was checked.
String identityLabel({required bool notYetChecked}) =>
    notYetChecked ? 'Not yet checked' : 'Verified';

String insuranceLabel({required bool selfDeclared}) =>
    selfDeclared ? 'Insurance (self-declared)' : 'Insured';
