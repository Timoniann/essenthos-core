using Essenthos.Core.Corpus;

namespace Essenthos.Core.Endpoints;

/// <summary>
/// What each text is, in one short sentence, in every language the interface speaks: the line a
/// list of texts shows beside the facts it lines up for comparison. The language, the date, the
/// books and the licence are columns of their own, so a line says what they cannot.
///
/// Keyed and looked up as <see cref="TextSummaries"/> is, which holds the longer account a text's
/// own page leads with.
/// </summary>
internal static class TextTaglines
{
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Written =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["BHSA"] = Say(
                "The Masoretic Hebrew Bible of the Leningrad Codex, with the ETCBC's linguistic annotation of every word.",
                "Масоретська гебрейська Біблія за Ленінградським кодексом, з лінгвістичною розміткою ETCBC для кожного слова.",
                "Die masoretische Hebräische Bibel nach dem Codex Leningradensis, mit der sprachlichen Annotation des ETCBC zu jedem Wort.",
                "La Biblia hebrea masorética del Códice de Leningrado, con la anotación lingüística del ETCBC en cada palabra."),
            ["SP"] = Say(
                "The Torah as the Samaritans have handed it down, in Stefan Schorch's critical edition.",
                "Тора в самарянській передачі, за критичним виданням Штефана Шорха.",
                "Die Tora in der Überlieferung der Samaritaner, in Stefan Schorchs kritischer Ausgabe.",
                "La Torá tal como la han transmitido los samaritanos, en la edición crítica de Stefan Schorch."),
            ["GEEZ81"] = Say(
                "The eighty-one-book Bible of the Ethiopian Orthodox Church in Ge'ez, with 1 Enoch and Jubilees.",
                "Біблія Ефіопської православної церкви мовою ґеез: вісімдесят одна книга, серед них 1 Єноха та Ювілеї.",
                "Die Bibel der Äthiopisch-Orthodoxen Kirche in Ge'ez: einundachtzig Bücher, darunter 1 Henoch und die Jubiläen.",
                "La Biblia de la Iglesia ortodoxa etíope en ge'ez: ochenta y un libros, entre ellos 1 Enoc y Jubileos."),
            ["CHARLES1913"] = Say(
                "Charles's 1 Enoch and Jubilees, translated from the Ethiopic (1913).",
                "1 Єноха та Ювілеї в перекладі Чарльза з ефіопської (1913).",
                "1 Henoch und die Jubiläen in Charles' Übersetzung aus dem Äthiopischen (1913).",
                "1 Enoc y Jubileos en la traducción de Charles del etíope (1913)."),
            ["NESTLE1904"] = Say(
                "Nestle's Greek New Testament of 1904, built from Tischendorf, Westcott–Hort and Weymouth, fully parsed.",
                "Грецький Новий Заповіт Нестле 1904 року, складений із Тішендорфа, Весткотта–Горта й Веймута, з повним морфологічним розбором.",
                "Nestles griechisches Neues Testament von 1904, aus Tischendorf, Westcott–Hort und Weymouth gebildet, vollständig morphologisch bestimmt.",
                "El Nuevo Testamento griego de Nestle de 1904, compuesto a partir de Tischendorf, Westcott–Hort y Weymouth, con análisis morfológico completo."),
            ["TISCH"] = Say(
                "Tischendorf's eighth critical edition, which weighed the Codex Sinaiticus he had found.",
                "Восьме критичне видання Тішендорфа, що спирається на знайдений ним Синайський кодекс.",
                "Tischendorfs achte kritische Ausgabe, gestützt auf den von ihm gefundenen Codex Sinaiticus.",
                "La octava edición crítica de Tischendorf, que se apoya en el Códice Sinaítico que él mismo halló."),
            ["WH1881"] = Say(
                "The Westcott–Hort Greek text, which put Vaticanus and Sinaiticus above the Received Text.",
                "Грецький текст Весткотта й Горта, що поставив Ватиканський і Синайський кодекси вище за Textus Receptus.",
                "Der griechische Text von Westcott und Hort, der Vaticanus und Sinaiticus über den Textus receptus stellte.",
                "El texto griego de Westcott y Hort, que antepuso el Vaticano y el Sinaítico al Texto Recibido."),
            ["TR1894"] = Say(
                "Scrivener's reconstruction of the Greek the King James translators followed.",
                "Реконструкція Скрівенера: грецький текст, за яким перекладали Біблію короля Якова.",
                "Scriveners Rekonstruktion des griechischen Textes, dem die Übersetzer der King James folgten.",
                "La reconstrucción de Scrivener del griego que siguieron los traductores de la King James."),
            ["TR1550"] = Say(
                "Stephanus's editio regia of 1550, the Received Text of the English Reformation.",
                "«Королівське видання» Стефана 1550 року — Textus Receptus англійської Реформації.",
                "Die Editio regia des Stephanus von 1550, der Textus receptus der englischen Reformation.",
                "La editio regia de Estéfano de 1550, el Texto Recibido de la Reforma inglesa."),
            ["RP2018"] = Say(
                "The Byzantine majority of the Greek manuscripts, as Robinson and Pierpont reconstructed it.",
                "Візантійська більшість грецьких рукописів у реконструкції Робінсона й Пірпонта.",
                "Die byzantinische Mehrheit der griechischen Handschriften, wie Robinson und Pierpont sie rekonstruierten.",
                "La mayoría bizantina de los manuscritos griegos, tal como la reconstruyeron Robinson y Pierpont."),
            ["GRCBRENT"] = Say(
                "The Septuagint in the Roman edition of 1587, as Brenton printed it facing his English.",
                "Септуагінта за римським виданням 1587 року, як Брентон надрукував її поруч зі своїм англійським перекладом.",
                "Die Septuaginta in der römischen Ausgabe von 1587, wie Brenton sie neben seiner englischen Übersetzung druckte.",
                "La Septuaginta en la edición romana de 1587, tal como Brenton la imprimió frente a su traducción inglesa."),
            ["SWETE"] = Say(
                "The Septuagint of Codex Vaticanus, as Swete printed it at Cambridge.",
                "Септуагінта за Ватиканським кодексом у кембриджському виданні Світа.",
                "Die Septuaginta des Codex Vaticanus, wie Swete sie in Cambridge druckte.",
                "La Septuaginta del Códice Vaticano, tal como Swete la imprimió en Cambridge."),
            ["SWETEOG"] = Say(
                "Daniel in the Septuagint's older Greek translation, printed by Swete beside Theodotion's.",
                "Даниїл у давнішому грецькому перекладі Септуагінти, надрукований Світом поруч із Теодотіоновим.",
                "Daniel in der älteren griechischen Übersetzung der Septuaginta, von Swete neben der des Theodotion gedruckt.",
                "Daniel en la traducción griega más antigua de la Septuaginta, impresa por Swete junto a la de Teodoción."),
            ["OTTLEY"] = Say(
                "Isaiah exactly as Codex Alexandrinus has it, printed by Ottley.",
                "Книга Ісаї точно так, як її містить Олександрійський кодекс, у виданні Оттлі.",
                "Jesaja genau so, wie der Codex Alexandrinus ihn bietet, gedruckt von Ottley.",
                "Isaías tal como lo trae el Códice Alejandrino, impreso por Ottley."),
            ["ALEX"] = Say(
                "The fifth-century Codex Alexandrinus, transcribed as its scribe wrote it.",
                "Олександрійський кодекс V століття, переписаний так, як його написав писар.",
                "Der Codex Alexandrinus aus dem fünften Jahrhundert, so transkribiert, wie sein Schreiber ihn schrieb.",
                "El Códice Alejandrino del siglo V, transcrito tal como lo escribió su copista."),
            ["CSLELIZABETH"] = Say(
                "The Church Slavonic Bible of 1751, still read in Orthodox worship, in modern spelling.",
                "Церковнослов'янська Біблія 1751 року, яку й досі читають у православному богослужінні, сучасним правописом.",
                "Die kirchenslawische Bibel von 1751, bis heute im orthodoxen Gottesdienst gelesen, in moderner Schreibweise.",
                "La Biblia eslava eclesiástica de 1751, leída aún en el culto ortodoxo, con ortografía moderna."),
            ["SBLGNT"] = Say(
                "Holmes's critical Greek text of 2010, decided apart from the Nestle line.",
                "Критичний грецький текст Голмса 2010 року, укладений незалежно від лінії Нестле.",
                "Holmes' kritischer griechischer Text von 2010, unabhängig von der Nestle-Linie erstellt.",
                "El texto griego crítico de Holmes de 2010, decidido al margen de la línea de Nestle."),
            ["SIN"] = Say(
                "The fourth-century Codex Sinaiticus, its New Testament as its scribe wrote it.",
                "Синайський кодекс IV століття — його Новий Заповіт так, як його написав писар.",
                "Der Codex Sinaiticus aus dem vierten Jahrhundert, sein Neues Testament, wie sein Schreiber es schrieb.",
                "El Códice Sinaítico del siglo IV, su Nuevo Testamento tal como lo escribió su copista."),
            ["VAT"] = Say(
                "The fourth-century Codex Vaticanus, its New Testament as far as the codex survives.",
                "Ватиканський кодекс IV століття — його Новий Заповіт, наскільки кодекс зберігся.",
                "Der Codex Vaticanus aus dem vierten Jahrhundert, sein Neues Testament, soweit der Kodex erhalten ist.",
                "El Códice Vaticano del siglo IV, su Nuevo Testamento hasta donde se conserva el códice."),
            ["KJV"] = Say(
                "The English Bible of 1611, in the modern standard text, with the Apocrypha.",
                "Англійська Біблія 1611 року в сучасному стандартному тексті, з апокрифами.",
                "Die englische Bibel von 1611 im heutigen Standardtext, mit den Apokryphen.",
                "La Biblia inglesa de 1611 en su texto estándar moderno, con los apócrifos."),
            ["TYN1534"] = Say(
                "Tyndale's New Testament, the first printed in English, in his own spelling.",
                "Новий Заповіт Тиндейла — перший, надрукований англійською, з його власним правописом.",
                "Tyndales Neues Testament, das erste gedruckte auf Englisch, in seiner eigenen Schreibung.",
                "El Nuevo Testamento de Tyndale, el primero impreso en inglés, con su propia ortografía."),
            ["GNV1599"] = Say(
                "The Bible of the Protestant exiles at Geneva, which England read before the King James.",
                "Біблія протестантських вигнанців у Женеві, яку Англія читала до Біблії короля Якова.",
                "Die Bibel der protestantischen Exilanten in Genf, die England vor der King James las.",
                "La Biblia de los exiliados protestantes en Ginebra, que Inglaterra leyó antes de la King James."),
            ["ASV"] = Say(
                "The American Revised Version: the King James line brought onto the critical Greek text.",
                "Американська редакція Revised Version: традиція Біблії короля Якова на основі критичного грецького тексту.",
                "Die amerikanische Revised Version: die Linie der King James auf den kritischen griechischen Text gebracht.",
                "La Revised Version americana: la línea de la King James llevada al texto griego crítico."),
            ["YLT"] = Say(
                "A strictly literal English that keeps the grammar of the Hebrew and Greek.",
                "Суворо буквальний англійський переклад, що зберігає граматику гебрейського й грецького тексту.",
                "Ein streng wörtliches Englisch, das die Grammatik des Hebräischen und Griechischen bewahrt.",
                "Un inglés estrictamente literal que conserva la gramática del hebreo y del griego."),
            ["JPS1917"] = Say(
                "The first English Bible made by Jews for Jews, from the Masoretic text.",
                "Перша англійська Біблія, зроблена євреями для євреїв, з масоретського тексту.",
                "Die erste englische Bibel von Juden für Juden, aus dem masoretischen Text.",
                "La primera Biblia inglesa hecha por judíos para judíos, a partir del texto masorético."),
            ["BSB"] = Say(
                "A modern English translation in which every word can be traced to the Hebrew or Greek.",
                "Сучасний англійський переклад, у якому кожне слово можна простежити до гебрейського чи грецького.",
                "Eine moderne englische Übersetzung, in der sich jedes Wort auf das Hebräische oder Griechische zurückführen lässt.",
                "Una traducción inglesa moderna en la que cada palabra remite al hebreo o al griego."),
            ["WEB"] = Say(
                "A modern English update of the American Standard Version, in the public domain.",
                "Сучасне оновлення Американської стандартної версії, у суспільному надбанні.",
                "Eine moderne Überarbeitung der American Standard Version, gemeinfrei.",
                "Una actualización moderna de la American Standard Version, de dominio público."),
            ["BBE"] = Say(
                "The Bible in a vocabulary of about a thousand English words.",
                "Біблія, викладена словником приблизно з тисячі англійських слів.",
                "Die Bibel in einem Wortschatz von etwa tausend englischen Wörtern.",
                "La Biblia en un vocabulario de unas mil palabras inglesas."),
            ["LUTH1912"] = Say(
                "Luther's German Bible in the churches' revision of 1912.",
                "Німецька Біблія Лютера в церковній редакції 1912 року.",
                "Luthers deutsche Bibel in der kirchlichen Revision von 1912.",
                "La Biblia alemana de Lutero en la revisión eclesiástica de 1912."),
            ["ELB1905"] = Say(
                "The literal German Bible of the Brethren, published at Elberfeld.",
                "Буквальна німецька Біблія «братів», видана в Ельберфельді.",
                "Die wörtliche deutsche Bibel der Brüderbewegung, in Elberfeld herausgegeben.",
                "La Biblia alemana literal de los Hermanos, publicada en Elberfeld."),
            ["RV1909"] = Say(
                "Reina's Spanish Bible as Valera revised it, in the edition of 1909.",
                "Іспанська Біблія Рейни в редакції Валери, видання 1909 року.",
                "Reinas spanische Bibel in Valeras Revision, Ausgabe von 1909.",
                "La Biblia española de Reina revisada por Valera, en la edición de 1909."),
            ["CUV"] = Say(
                "The Chinese Union Version, the Bible of most Chinese Protestants, in traditional characters.",
                "Китайська Об'єднана версія, Біблія більшості китайських протестантів, традиційними ієрогліфами.",
                "Die chinesische Union Version, die Bibel der meisten chinesischen Protestanten, in Langzeichen.",
                "La Versión de la Unión china, la Biblia de la mayoría de los protestantes chinos, en caracteres tradicionales."),
            ["CUVS"] = Say(
                "The Chinese Union Version in simplified characters.",
                "Китайська Об'єднана версія спрощеними ієрогліфами.",
                "Die chinesische Union Version in Kurzzeichen.",
                "La Versión de la Unión china en caracteres simplificados."),
            ["KRV"] = Say(
                "The Korean Revised Version of 1961, the Bible of Korean Protestants until 1998.",
                "Корейська переглянута версія 1961 року, Біблія корейських протестантів до 1998 року.",
                "Die koreanische Revised Version von 1961, bis 1998 die Bibel der koreanischen Protestanten.",
                "La Versión Revisada coreana de 1961, la Biblia de los protestantes coreanos hasta 1998."),
            ["RUSV"] = Say(
                "The Russian Synodal translation of 1876, with the books it marks as non-canonical.",
                "Російський Синодальний переклад 1876 року, разом із книгами, які він позначає як неканонічні.",
                "Die russische Synodalübersetzung von 1876, mit den Büchern, die sie als nichtkanonisch kennzeichnet.",
                "La traducción sinodal rusa de 1876, con los libros que marca como no canónicos."),
            ["UBIO"] = Say(
                "Ivan Ohienko's Ukrainian Bible, translated from the Hebrew and Greek.",
                "Українська Біблія Івана Огієнка, перекладена з гебрейської та грецької.",
                "Iwan Ohijenkos ukrainische Bibel, aus dem Hebräischen und Griechischen übersetzt.",
                "La Biblia ucraniana de Iván Ohienko, traducida del hebreo y del griego."),
            ["UKR1871"] = Say(
                "The first complete Bible in modern literary Ukrainian, by Kulish, Puliui and Nechui-Levytsky.",
                "Перша повна Біблія сучасною літературною українською — Куліша, Пулюя й Нечуя-Левицького.",
                "Die erste vollständige Bibel im modernen literarischen Ukrainisch, von Kulisch, Puljuj und Netschuj-Lewyzkyj.",
                "La primera Biblia completa en ucraniano literario moderno, de Kulish, Puliui y Nechui-Levytski."),
            ["NPU2022"] = Say(
                "A new translation into present-day Ukrainian: the New Testament and the Psalms.",
                "Новий переклад сучасною українською: Новий Заповіт і Псалми.",
                "Eine neue Übersetzung ins heutige Ukrainisch: das Neue Testament und die Psalmen.",
                "Una nueva traducción al ucraniano actual: el Nuevo Testamento y los Salmos."),
            ["NPK2023"] = Say(
                "Biblica's New Testament in present-day Slovak, in plain sentences.",
                "Новий Заповіт сучасною словацькою від Biblica, простими реченнями.",
                "Biblicas Neues Testament im heutigen Slowakisch, in schlichten Sätzen.",
                "El Nuevo Testamento de Biblica en eslovaco actual, en frases sencillas."),
            ["BEREIA"] = Say(
                "A Brazilian Portuguese Bible begun from the Berean's English and revised against the originals, in the public domain.",
                "Бразильська португальська Біблія, почата з англійської Берейської й звірена з оригіналами, у суспільному надбанні.",
                "Eine brasilianisch-portugiesische Bibel, aus dem Englischen der Berean begonnen und an den Urtexten überarbeitet, gemeinfrei.",
                "Una Biblia en portugués de Brasil, iniciada desde el inglés de la Berean y revisada con los originales, de dominio público."),
            ["NBV2007"] = Say(
                "Biblica's Bible in present-day Brazilian Portuguese, in plain sentences.",
                "Біблія Biblica сучасною бразильською португальською, простими реченнями.",
                "Biblicas Bibel im heutigen brasilianischen Portugiesisch, in schlichten Sätzen.",
                "La Biblia de Biblica en portugués actual de Brasil, en frases sencillas."),
            ["SNC2012"] = Say(
                "Biblica's New Testament in present-day Czech, a paraphrase that explains as it goes.",
                "Новий Заповіт сучасною чеською від Biblica, переказ, що пояснює по ходу.",
                "Biblicas Neues Testament im heutigen Tschechisch, eine Paraphrase, die im Übersetzen erklärt.",
                "El Nuevo Testamento de Biblica en checo actual, una paráfrasis que explica a medida que traduce."),
            ["NEN2015"] = Say(
                "Biblica's Bible in present-day Swahili, under an open licence.",
                "Біблія Biblica сучасною мовою суахілі, під відкритою ліцензією.",
                "Biblicas Bibel im heutigen Swahili, unter offener Lizenz.",
                "La Biblia de Biblica en suajili actual, con licencia abierta."),
            ["ASD2025"] = Say(
                "Biblica's Bible in present-day Tagalog, the first here, under an open licence.",
                "Біблія Biblica сучасною тагальською, перша тут, під відкритою ліцензією.",
                "Biblicas Bibel im heutigen Tagalog, die erste hier, unter offener Lizenz.",
                "La Biblia de Biblica en tagalo actual, la primera aquí, con licencia abierta."),
            ["ELBBK2019"] = Say(
                "The unrevised Elberfelder in today's words, with its footnotes, unchanged.",
                "Неперероблена Ельберфельдська Біблія сучасними словами, з примітками, без змін.",
                "Die unrevidierte Elberfelder in heutigen Wörtern, mit ihren Fußnoten, unverändert.",
                "La Elberfelder sin revisar con palabras de hoy, con sus notas, sin cambios."),
            ["TKW1906"] = Say(
                "The German scholars' Bible of Kautzsch and Weizsäcker, which names God Jahwe.",
                "Німецька Біблія науковців Каутча й Вайцзеккера, що називає Бога Jahwe.",
                "Die Gelehrtenbibel von Kautzsch und Weizsäcker, die Gott Jahwe nennt.",
                "La Biblia de los eruditos alemanes Kautzsch y Weizsäcker, que llama a Dios Jahwe."),
            ["TAMOV1957"] = Say(
                "The Tamil Old Version as printed in 1957, the Bible of generations of Tamil churches.",
                "Тамільська Стара версія у виданні 1957 року, Біблія поколінь тамільських церков.",
                "Die tamilische Old Version im Druck von 1957, die Bibel von Generationen tamilischer Gemeinden.",
                "La Old Version tamil impresa en 1957, la Biblia de generaciones de iglesias tamiles."),
            ["SZ2016"] = Say(
                "Biblica's New Testament in present-day Polish, in plain sentences.",
                "Новий Заповіт сучасною польською від Biblica, простими реченнями.",
                "Biblicas Neues Testament im heutigen Polnisch, in schlichten Sätzen.",
                "El Nuevo Testamento de Biblica en polaco actual, en frases sencillas."),
            ["CSP2009"] = Say(
                "A Czech translation made to be studied, with notes on the literal wording.",
                "Чеський переклад для вивчення, з примітками про буквальне формулювання.",
                "Eine tschechische Übersetzung zum Studieren, mit Anmerkungen zum wörtlichen Wortlaut.",
                "Una traducción checa hecha para estudiar, con notas sobre la formulación literal."),
            ["BKR1613"] = Say(
                "The Czech Bible of the Unity of the Brethren, in its edition of 1613.",
                "Чеська Біблія Єдності братів у виданні 1613 року.",
                "Die tschechische Bibel der Brüderunität in der Ausgabe von 1613.",
                "La Biblia checa de la Unidad de los Hermanos, en su edición de 1613."),
            ["UBG2018"] = Say(
                "The Gdańsk Bible of 1632 brought into present-day Polish.",
                "Ґданська Біблія 1632 року, переведена на сучасну польську.",
                "Die Danziger Bibel von 1632 im heutigen Polnisch.",
                "La Biblia de Gdansk de 1632 llevada al polaco actual."),
            ["PESHITTA"] = Say(
                "The Syriac Old Testament, translated from the Hebrew.",
                "Сирійський Старий Завіт, перекладений з гебрейської.",
                "Das syrische Alte Testament, aus dem Hebräischen übersetzt.",
                "El Antiguo Testamento siríaco, traducido del hebreo."),
            ["ONKELOS"] = Say(
                "The Aramaic Torah read in the synagogue.",
                "Арамейська Тора, яку читали в синагозі.",
                "Die aramäische Tora der Synagoge.",
                "La Torá aramea leída en la sinagoga."),
            ["TGJONATHAN"] = Say(
                "The Aramaic translation of the Prophets.",
                "Арамейський переклад Пророків.",
                "Die aramäische Übersetzung der Propheten.",
                "La traducción aramea de los Profetas."),
            ["TGWRITINGS"] = Say(
                "Aramaic translations of the Psalms, Job, Proverbs and the Scrolls.",
                "Арамейські переклади Псалмів, Йова, Приповістей і Сувоїв.",
                "Aramäische Übersetzungen der Psalmen, Hiobs, der Sprüche und der Rollen.",
                "Traducciones arameas de los Salmos, Job, Proverbios y los Rollos."),
            ["BG1881"] = Say(
                "The Polish Protestant Bible of 1632, in the edition of 1881.",
                "Польська протестантська Біблія 1632 року у виданні 1881 року.",
                "Die polnische protestantische Bibel von 1632 in der Ausgabe von 1881.",
                "La Biblia protestante polaca de 1632, en la edición de 1881."),
            ["LSG1910"] = Say(
                "Louis Segond's French Bible in the 1910 revision, long the Bible of French Protestants.",
                "Французька Біблія Луї Сегона в редакції 1910 року, що довго була Біблією французьких протестантів.",
                "Louis Segonds französische Bibel in der Revision von 1910, lange die Bibel der französischen Protestanten.",
                "La Biblia francesa de Louis Segond en la revisión de 1910, durante décadas la de los protestantes franceses."),
            ["JND2024"] = Say(
                "Darby's French Bible of 1885, in the 2024 revision released free of rights.",
                "Французька Біблія Дарбі 1885 року в редакції 2024 року, вільній від прав.",
                "Darbys französische Bibel von 1885 in der rechtefreien Revision von 2024.",
                "La Biblia francesa de Darby de 1885, en la revisión de 2024 libre de derechos."),
            ["SCH1951"] = Say(
                "Schlachter's German Bible in the Geneva Bible Society's revision of 1951.",
                "Німецька Біблія Шлахтера в редакції Женевського біблійного товариства 1951 року.",
                "Schlachters deutsche Bibel in der Revision der Genfer Bibelgesellschaft von 1951.",
                "La Biblia alemana de Schlachter en la revisión de 1951 de la Sociedad Bíblica de Ginebra."),
            ["RLT2018"] = Say(
                "A light modern revision of the King James Version, with the divine name as Yhwh.",
                "Легка сучасна редакція Біблії короля Якова, з Божим ім'ям як Yhwh.",
                "Eine behutsame moderne Revision der King James Version, mit dem Gottesnamen als Yhwh.",
                "Una revisión moderna y ligera de la King James Version, con el nombre divino como Yhwh."),
            ["ALM1911"] = Say(
                "Almeida's Bible, the first in Portuguese, in the Revista e Corrigida.",
                "Біблія Алмейди, перша португальською, у редакції Revista e Corrigida.",
                "Almeidas Bibel, die erste auf Portugiesisch, in der Revista e Corrigida.",
                "La Biblia de Almeida, la primera en portugués, en la Revista e Corrigida."),
            ["AVD1865"] = Say(
                "The Van Dyck Arabic Bible of the Protestant churches, fully vowelled.",
                "Арабська Біблія Ван Дейка, Біблія протестантських церков, з повною огласовкою.",
                "Die arabische Van-Dyck-Bibel der protestantischen Kirchen, voll vokalisiert.",
                "La Biblia árabe de Van Dyck de las iglesias protestantes, totalmente vocalizada."),
            ["IRV2019"] = Say(
                "The Indian Revised Version, the one complete Hindi Bible under an open licence.",
                "Індійська переглянута версія — єдина повна Біблія мовою гінді під відкритою ліцензією.",
                "Die Indian Revised Version, die einzige vollständige Hindi-Bibel unter offener Lizenz.",
                "La Indian Revised Version, la única Biblia completa en hindi con licencia abierta."),
            ["IRVBEN"] = Say(
                "The Indian Revised Version in Bengali, under an open licence.",
                "Індійська переглянута версія бенгальською, під відкритою ліцензією.",
                "Die Indian Revised Version auf Bengalisch, unter offener Lizenz.",
                "La Indian Revised Version en bengalí, con licencia abierta."),
            ["IRVASM"] = Say(
                "The Indian Revised Version in Assamese, the first open Assamese Bible.",
                "Індійська переглянута версія ассамською — перша відкрита ассамська Біблія.",
                "Die Indian Revised Version auf Assamesisch, die erste offene assamesische Bibel.",
                "La Indian Revised Version en asamés, la primera Biblia abierta en asamés."),
            ["OHCB"] = Say(
                "Biblica's Bible in present-day Hausa, under an open licence.",
                "Біблія Biblica сучасною мовою хауса, під відкритою ліцензією.",
                "Biblicas Bibel im heutigen Hausa, unter offener Lizenz.",
                "La Biblia de Biblica en hausa actual, con licencia abierta."),
            ["IRVGUJ"] = Say(
                "The Indian Revised Version in Gujarati, under an open licence.",
                "Індійська переглянута версія мовою гуджараті, під відкритою ліцензією.",
                "Die Indian Revised Version auf Gujarati, unter offener Lizenz.",
                "La Indian Revised Version en guyaratí, con licencia abierta."),
            ["IRVKAN"] = Say(
                "The Indian Revised Version in Kannada, under an open licence.",
                "Індійська переглянута версія мовою каннада, під відкритою ліцензією.",
                "Die Indian Revised Version auf Kannada, unter offener Lizenz.",
                "La Indian Revised Version en canarés, con licencia abierta."),
            ["IRVMAL"] = Say(
                "The Indian Revised Version in Malayalam, under an open licence.",
                "Індійська переглянута версія мовою малаялам, під відкритою ліцензією.",
                "Die Indian Revised Version auf Malayalam, unter offener Lizenz.",
                "La Indian Revised Version en malayalam, con licencia abierta."),
            ["IRVMAR"] = Say(
                "The Indian Revised Version in Marathi, under an open licence.",
                "Індійська переглянута версія мовою маратхі, під відкритою ліцензією.",
                "Die Indian Revised Version auf Marathi, unter offener Lizenz.",
                "La Indian Revised Version en maratí, con licencia abierta."),
            ["IRVPAN"] = Say(
                "The Indian Revised Version in Punjabi, under an open licence.",
                "Індійська переглянута версія мовою панджабі, під відкритою ліцензією.",
                "Die Indian Revised Version auf Pandschabi, unter offener Lizenz.",
                "La Indian Revised Version en panyabí, con licencia abierta."),
            ["IRVTAM"] = Say(
                "The Indian Revised Version in Tamil, under an open licence.",
                "Індійська переглянута версія тамільською, під відкритою ліцензією.",
                "Die Indian Revised Version auf Tamil, unter offener Lizenz.",
                "La Indian Revised Version en tamil, con licencia abierta."),
            ["IRVTEL"] = Say(
                "The Indian Revised Version in Telugu, under an open licence.",
                "Індійська переглянута версія мовою телугу, під відкритою ліцензією.",
                "Die Indian Revised Version auf Telugu, unter offener Lizenz.",
                "La Indian Revised Version en telugu, con licencia abierta."),
            ["IRVURD"] = Say(
                "The Indian Revised Version in Urdu, written in Devanagari, under an open licence.",
                "Індійська переглянута версія мовою урду, записаною деванагарі, під відкритою ліцензією.",
                "Die Indian Revised Version auf Urdu in Devanagari-Schrift, unter offener Lizenz.",
                "La Indian Revised Version urdu en escritura devanagari, con licencia abierta."),
            ["UST"] = Say(
                "unfoldingWord's plain-English companion to the Literal Text, tied word by word to the originals.",
                "Простий англійський супутник Буквального тексту unfoldingWord, пов'язаний з оригіналами слово в слово.",
                "Der schlichte englische Begleiter des Literal Text von unfoldingWord, Wort für Wort mit den Urtexten verknüpft.",
                "El compañero en inglés sencillo del Literal Text de unfoldingWord, vinculado palabra por palabra a los originales."),
            ["VIGLT"] = Say(
                "A literal Vietnamese New Testament and Ruth, tied word by word to the originals.",
                "Буквальний в'єтнамський Новий Заповіт і Книга Рут, пов'язані з оригіналами слово в слово.",
                "Ein wörtliches vietnamesisches Neues Testament mit Rut, Wort für Wort mit den Urtexten verknüpft.",
                "Un Nuevo Testamento y Rut vietnamitas literales, vinculados palabra por palabra a los originales."),
            ["BRENTON"] = Say(
                "Brenton's English translation of the Septuagint, verse for verse with its Greek.",
                "Англійський переклад Септуагінти Брентона, вірш у вірш із її грецьким текстом.",
                "Brentons englische Übersetzung der Septuaginta, Vers für Vers mit ihrem griechischen Text.",
                "La traducción inglesa de la Septuaginta de Brenton, versículo a versículo con su griego."),
            ["DRA"] = Say(
                "The English Catholic Bible from the Latin Vulgate, in Challoner's revision.",
                "Англійська католицька Біблія з латинської Вульгати в редакції Чаллонера.",
                "Die englische katholische Bibel aus der lateinischen Vulgata, in Challoners Revision.",
                "La Biblia católica inglesa traducida de la Vulgata latina, en la revisión de Challoner."),
            ["VULGCLEM"] = Say(
                "The Latin Vulgate in the Clementine edition, the Catholic Church's text until 1979.",
                "Латинська Вульгата в Климентинському виданні, офіційний текст Католицької церкви до 1979 року.",
                "Die lateinische Vulgata in der Clementina, bis 1979 der Text der katholischen Kirche.",
                "La Vulgata latina en la edición clementina, texto de la Iglesia católica hasta 1979."),
            ["ULT"] = Say(
                "unfoldingWord's literal revision of the American Standard Version, every word tied by hand to the original.",
                "Буквальна редакція Американської стандартної версії від unfoldingWord, де кожне слово вручну пов'язане з оригіналом.",
                "Die wörtliche Revision der American Standard Version von unfoldingWord, jedes Wort von Hand mit dem Original verbunden.",
                "La revisión literal de la American Standard Version de unfoldingWord, con cada palabra unida a mano al original."),
        };

    /// <summary>
    /// The line for the text with this identifier, looked up under the identifier and under every
    /// spelling it answers to. Null for a text nobody has described yet.
    /// </summary>
    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> WithPortuguese =
        new(() => PortugueseText.Merge(Written, "taglines"));

    public static IReadOnlyDictionary<string, string>? For(string slug)
    {
        var written = WithPortuguese.Value;
        if (written.TryGetValue(slug, out var tagline))
        {
            return tagline;
        }

        return TextAliases.Of(slug)
            .Select(alias => written.GetValueOrDefault(alias))
            .FirstOrDefault(found => found is not null);
    }

    private static IReadOnlyDictionary<string, string> Say(string en, string uk, string de, string es) =>
        new Dictionary<string, string> { ["en"] = en, ["uk"] = uk, ["de"] = de, ["es"] = es };
}
