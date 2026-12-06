# تقرير الجاهزية والإطلاق — Psychiatric Clinic

**التاريخ:** 6 ديسمبر 2026  
**المستودع:** mahmoudfarhatwork-hub/psychiatrist-  
**Main commit:** 813b0642ba5d774ae7bbdb0e58e8e6b3566396e2  
**الإصدار:** 0.5.4-preview

## الحكم

**نسخة Development Preview، وليست V1 تجارية أو سريرية.** لا تدخل بيانات مرضى حقيقية.

## ما تم دمجه

تم دمج PR #5 إلى `main` بتاريخ 6 ديسمبر:
- مثبت Windows x64 لكل مستخدم.
- نشر self-contained package مع SQLCipher وOpenSSL والملفات القانونية المطلوبة.
- نسخ احتياطي مشفر يومي مع احتفاظ 30 يومًا أثناء تشغيل التطبيق.
- حماية من فتح قاعدة بيانات بإصدار مخطط غير مدعوم.
- اختبارات تثبيت وإزالة المثبت مع الحفاظ على مجلد بيانات المستخدم.
- قائمة قبول يدوية عربية ودليل تثبيت وتقرير جاهزية.

[PR #5 — merged](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/pull/5)

## أدلة الاختبار المتطابقة مع رأس PR قبل الدمج

| الاختبار | النتيجة |
|---|---:|
| .NET automated tests | **54/54 ناجح** |
| SQLCipher native build | ناجح |
| XAML/source/schema validation | ناجح |
| Windows Release build | ناجح |
| Self-contained Windows x64 publish | ناجح |
| Inno Setup compile | ناجح |
| Install/uninstall smoke test | ناجح |
| الحفاظ على user data أثناء uninstall | ناجح |
| Installed WPF UI sandbox | **14/14 ناجحة** |

- [Windows CI run 47368053114](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053114)
- [WPF sandbox run 47368053110](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47368053110)

جميع اختبارات الواجهة تمت على GitHub-hosted Windows VM مؤقتة وببيانات اصطناعية. 14 حالة غطت التثبيت والإعداد والمريض والتاريخ السريري والجلسة والموعد والتحصيل والمصروف وكلمة المرور والقفل والنسخ المشفر والإزالة مع الاحتفاظ ببيانات المستخدم.

## حالة CI على Main بعد الدمج

تشغيل [47617249968](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47617249968) لم يبدأ أي خطوة؛ لم يخصص GitHub Windows Runner (runner_id=0). إعادة التشغيل واجهت عدم تخصيص Runner مرة أخرى، وسجل الخطوات فارغ. لم ينتج عن هذا السجل خطأ ترجمة أو اختبار، لكنه يعني أن إعادة تحقق post-merge على main ما زالت مطلوبة.

## تحسينات PR #7 — غير معتمدة بعد

[PR #7](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/pull/7) في حالة Draft وعلى فرع منفصل، ويحتوي على:
- معاينة PDF صفحة بصفحة من الذاكرة.
- تصدير CSV لملخص مالي مجمّع للفترة المختارة دون بيانات مرضى أو تفاصيل سريرية.

تشغيلا Windows CI وWPF sandbox الأحدث رقم [47619470936](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47619470936) و[47619470927](https://github.com/mahmoudfarhatwork-hub/psychiatrist-/actions/runs/47619470927) فشلا قبل تنفيذ أي خطوة؛ سجلات jobs تظهر `runner_id=0` و`steps=[]` دون Runner أو Logs. هذا لا يثبت نجاح أو فشل ترجمة الكود. صفحة حالة GitHub أظهرت أن Actions تعمل طبيعيًا في 6 ديسمبر، لذا السبب المحدد لهذا المستودع غير محسوم. لا تدمج PR #7 حتى تنجح اختبارات Windows وواجهة WPF. تم تعديل سطر TargetFramework في مشروع الاختبارات فقط لمواءمة Windows SDK؛ لم تتغير الاختبارات أو Assertions.

## الحزمة المتاحة

الحزمة المولدة من رأس PR #5 المطابق لمحتوى main:
- PsychiatricClinic.exe
- PsychiatricClinic-Setup.exe
- مجلد النشر الكامل x64 ومكتبات SQLCipher/OpenSSL
- SHA256SUMS.txt

بصمة Setup.exe:
`b5b15ba3d54813294ccc184487d4fbf70fce7b6b258e51ba39c6dcb47bbc7459`

المثبت غير موقع رقميًا وقد يظهر تحذير ناشر غير معروف من SmartScreen. الحزمة Preview وليست توزيعًا تجاريًا.

## النواقص الهندسية

1. التحقق من بناء وتشغيل PDF preview وCSV export الجديدين.
2. الإنجليزية الكاملة ومبدل اللغة.
3. الثيمات وإمكانية الوصول وأيقونة تطبيق مكتملة.
4. تقارير مالية تفصيلية ومصالحة تتجاوز الملخص المجمع.
5. اختبار ترقية/reinstall على أجهزة Windows مدعومة.
6. اختبارات فشل وانقطاع لكل مراحل النسخ والاستعادة.
7. جرد كامل لتراخيص الحزم والمكتبات الأصلية وتضمين إخطاراتها.
8. توقيع موثوق للمثبت وسياسة تحديث وتوزيع.

## بوابات بشرية لا يمكن اعتبارها مكتملة بالـCI

- مراجعة أمنية مستقلة للتخزين والمفاتيح وملفات Windows والتسريبات المحتملة.
- مراجعة الخصوصية والقانون المحلي.
- اعتماد طبيب نفسي لسير العمل والنماذج والمصطلحات والوصفات والمطبوعات.
- قبول يدوي على جهاز العيادة والطابعات الفعلية.
- اعتماد تراخيص التوزيع التجاري والتوقيع الرقمي.

## الخلاصة

الاختبارات المتاحة تثبت نجاح مجموعة محددة من المسارات الآلية، ولا تعني أن التطبيق معتمد طبيًا أو قانونيًا أو جاهز لتخزين بيانات مرضى حقيقية. لا تستخدم النسخة الحالية في عيادة فعلية قبل إغلاق بوابات الإطلاق واعتمادها من المختصين.
