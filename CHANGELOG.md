# Changelog

## [1.7.0](https://github.com/benomine/Bilrost/compare/v1.6.0...v1.7.0) (2027-01-02)


### Features

* **data:** crée la table d'un enregistrement mappé avec le dialecte ([4bcfc18](https://github.com/benomine/Bilrost/commit/4bcfc1882620d467fabb3a611eab3e1e59d3a98ca4fa5e8c9b57a7d581afdc0b))

## [1.6.0](https://github.com/benomine/Bilrost/compare/v1.5.0...v1.6.0) (2027-01-01)


### Features

* **mapping:** coloration syntaxique du Format avec StringSyntax ([3622406](https://github.com/benomine/Bilrost/commit/3622406f5e1097a3a877ea6d27ad92b0a19fcdd12d38ff5f44888b5d963e0854))
* **mapping:** générer le fixed-width et l'Excel depuis les attributs [Field] ([a5ffcaf](https://github.com/benomine/Bilrost/commit/a5ffcaf34c635c2ccafac5271a1501e43fe86ea902138134dbbfb34a92ecc85f))
* **mapping:** générer les délégués de parsing et d'écriture depuis les attributs [Field] ([76cdcee](https://github.com/benomine/Bilrost/commit/76cdcee7d348cbeae53d2f2407c52de566cc2e1f4185befb32d868d407b67f72))

## [1.5.0](https://github.com/benomine/Bilrost/compare/v1.4.0...v1.5.0) (2027-01-01)


### Features

* petit logo pour readme ([5bf1e9a](https://github.com/benomine/Bilrost/commit/5bf1e9ade78a2d32dfe4ab535abb04dfd70e97a53501ce72d72c8e1fbbd009b5))
* petit logo pour readme ([82fa8de](https://github.com/benomine/Bilrost/commit/82fa8dec182954da63ae842048f16096af1842c2333b3e207d78885e2fd7b646))

## [1.4.0](https://github.com/benomine/Bilrost/compare/v1.3.0...v1.4.0) (2026-12-31)


### Features

* **mysql:** injecter un MySqlDataSource partagé avec l'application ([4bbc30b](https://github.com/benomine/Bilrost/commit/4bbc30b17380c70cb698606c5a348296dddf18d43ac02638979390889ca096bf))

## [1.3.0](https://github.com/benomine/Bilrost/compare/v1.2.0...v1.3.0) (2026-12-31)


### Features

* **postgres:** injecter un NpgsqlDataSource partagé avec l'application ([304c75a](https://github.com/benomine/Bilrost/commit/304c75a701871e7cb27fd301bd7a009a50480d94957534b697e016209b555112))

## [1.2.0](https://github.com/benomine/Bilrost/compare/v1.1.0...v1.2.0) (2026-12-31)


### Features

* ajout release-please ([0c0c15e](https://github.com/benomine/Bilrost/commit/0c0c15ea8a68308e18fd1aab1cd4f1bf4cbc210433a69b9f541c9e752433e7d5))
* remove sha to enable release please ([3d3f439](https://github.com/benomine/Bilrost/commit/3d3f4392ec48c248e3b29063175bf21063845de54e5cc8769e34e2cb0aa6145f))
* Séparation MySql-MariaDb ([f3b3588](https://github.com/benomine/Bilrost/commit/f3b3588600c3f3936b77cc279f1758f69b10525524cd483ab41f9be1933e6ccb))
* **tests:** couvrir le cycle de vie des readers/writers CSV et Excel ([b62af38](https://github.com/benomine/Bilrost/commit/b62af38cd408425d97570f9d0b1c1c0336e92b54ca59a70cef1c54d618cd80d1))
* **tests:** couvrir les adaptateurs d'items, la durée et l'agrégateur de listeners ([1d37268](https://github.com/benomine/Bilrost/commit/1d37268533bbea141a0c46bd73aaa414f4475b219a385ad30e2dc53e71a5741e))


### Bug Fixes

* checkout v7 ([b3b95f5](https://github.com/benomine/Bilrost/commit/b3b95f58b3eda881ff3c59a239c110a9864963a3ac44be42f4e3e002ae1620ee))
* **ci:** connexion MySQL/MariaDB et échec honnête des publications ([3c5e636](https://github.com/benomine/Bilrost/commit/3c5e6364986e069a19c27db3354c75e8893ce9c51bc18f6de450da50ab6407c4))
* Correction integration tests ([6a4c9d8](https://github.com/benomine/Bilrost/commit/6a4c9d8dce2dff7890b4e206ba6541022a50db30722eca64404a0907ca75c683))
* Correction integration tests ([5c400c6](https://github.com/benomine/Bilrost/commit/5c400c67962b232f13f7d2b6dafcbf7cf0090b52da12f88bdebbb6c4529b43cd))
* Correction mutato ([8d06e92](https://github.com/benomine/Bilrost/commit/8d06e92ceae78f32582f4446fdc5549a3d612daa3f7992d5c8e77ab0e788a8f8))
* Correction playwright ([61d737e](https://github.com/benomine/Bilrost/commit/61d737e20ebae6bbaf61180fddc3add2cdd6081c6977b525f0abaeab06e62268))
* Correction tests + docs ([44d560d](https://github.com/benomine/Bilrost/commit/44d560d7b9e8a1c52fe00d313cbb6ece84792969ef2edc031f9311083465e47b))
* correction workflows docs ([e4b1795](https://github.com/benomine/Bilrost/commit/e4b17955008f0685d2431a055a9222bcbc34afe8606a368ff627ad3b4ff93373))
* **data:** advance the Utf8JsonReader before reading an execution context ([32df151](https://github.com/benomine/Bilrost/commit/32df151ce99b32ded5745d88890e21a1a9defc021274cc0dd68c1a4fc338081f))
* global gitignore messing around ([92454e3](https://github.com/benomine/Bilrost/commit/92454e363b8537f9e23be5927d8a1055df4fd111d3e1a57526d4b1c13ea3ac07))
* Mutato not handling sha256 ([9d5c10b](https://github.com/benomine/Bilrost/commit/9d5c10bff214e7450ccc82df3be1ea73fedfe8350d0f34b3d863139afb4bdd9f))
* **playwright:** retirer les assertions de pagination du spec ([d49c2e2](https://github.com/benomine/Bilrost/commit/d49c2e240bf4d08be5e14aa6f5bf240436d6a4059daf926e3cacb2ecd877285b))
* Windows Unix tests ([4cd0a68](https://github.com/benomine/Bilrost/commit/4cd0a683e1dfa00a85cb987dbb8c7b127b007bfa5d28b2e0480db2042b372e7e))


### Performance Improvements

* **data:** supprime le contexte JSON source-généré inutilisé ([675c374](https://github.com/benomine/Bilrost/commit/675c3743dd2e84a41b4fd9734d13102d07e8d1bffa7f42ac5de4f461109652ef))

## [1.1.0](https://github.com/benomine/Bilrost/compare/v1.0.0...v1.1.0) (2026-12-31)


### Features

* remove sha to enable release please ([3d3f439](https://github.com/benomine/Bilrost/commit/3d3f4392ec48c248e3b29063175bf21063845de54e5cc8769e34e2cb0aa6145f))

## 1.0.0 (2026-12-31)


### Features

* ajout release-please ([0c0c15e](https://github.com/benomine/Bilrost/commit/0c0c15ea8a68308e18fd1aab1cd4f1bf4cbc210433a69b9f541c9e752433e7d5))
* Séparation MySql-MariaDb ([f3b3588](https://github.com/benomine/Bilrost/commit/f3b3588600c3f3936b77cc279f1758f69b10525524cd483ab41f9be1933e6ccb))


### Bug Fixes

* checkout v7 ([b3b95f5](https://github.com/benomine/Bilrost/commit/b3b95f58b3eda881ff3c59a239c110a9864963a3ac44be42f4e3e002ae1620ee))
* Correction integration tests ([6a4c9d8](https://github.com/benomine/Bilrost/commit/6a4c9d8dce2dff7890b4e206ba6541022a50db30722eca64404a0907ca75c683))
* Correction integration tests ([5c400c6](https://github.com/benomine/Bilrost/commit/5c400c67962b232f13f7d2b6dafcbf7cf0090b52da12f88bdebbb6c4529b43cd))
* Correction mutato ([8d06e92](https://github.com/benomine/Bilrost/commit/8d06e92ceae78f32582f4446fdc5549a3d612daa3f7992d5c8e77ab0e788a8f8))
* Correction playwright ([61d737e](https://github.com/benomine/Bilrost/commit/61d737e20ebae6bbaf61180fddc3add2cdd6081c6977b525f0abaeab06e62268))
* Correction tests + docs ([44d560d](https://github.com/benomine/Bilrost/commit/44d560d7b9e8a1c52fe00d313cbb6ece84792969ef2edc031f9311083465e47b))
* global gitignore messing around ([92454e3](https://github.com/benomine/Bilrost/commit/92454e363b8537f9e23be5927d8a1055df4fd111d3e1a57526d4b1c13ea3ac07))
* Mutato not handling sha256 ([9d5c10b](https://github.com/benomine/Bilrost/commit/9d5c10bff214e7450ccc82df3be1ea73fedfe8350d0f34b3d863139afb4bdd9f))
* Windows Unix tests ([4cd0a68](https://github.com/benomine/Bilrost/commit/4cd0a683e1dfa00a85cb987dbb8c7b127b007bfa5d28b2e0480db2042b372e7e))
