using System;
using System.Globalization;
using System.Linq;
using System.Collections;
using System.Net;
using Cysharp.Threading.Tasks;
using MajdataNet.Client;
using MajdataNet.Client.Models;
using MajdataPlay.Net;
using MajdataPlay.Tests.Game.Misc.Support;
using UnityEngine.TestTools;
using NUnit.Framework;

#nullable enable
namespace MajdataPlay.Tests.Game.Misc.Net
{
    /// <summary>Pins the backend's numeric business-code contract and preserves optional or unknown status codes.</summary>
    public class ApiReturnCodeTests
    {
        /// <summary>Checks the published number of every backend code.</summary>
        /// <param name="code">The declared business code.</param>
        /// <param name="expected">The number the backend sends on the wire.</param>
        [TestCase(ApiReturnCode.Error, -114514)]
        [TestCase(ApiReturnCode.Success, 114514)]
        [TestCase(ApiReturnCode.InvalidValue, 40000)]
        [TestCase(ApiReturnCode.PayloadRequired, 40001)]
        [TestCase(ApiReturnCode.TooManyElements, 40002)]
        [TestCase(ApiReturnCode.NoSuchItem, 40400)]
        [TestCase(ApiReturnCode.ApiNotSupported, 40499)]
        [TestCase(ApiReturnCode.ItemAlreadyExists, 40900)]
        [TestCase(ApiReturnCode.ItemDeleted, 41000)]
        [TestCase(ApiReturnCode.PayloadTooLarge, 41300)]
        [TestCase(ApiReturnCode.FormatNotSupported, 41500)]
        [TestCase(ApiReturnCode.TooManyRequests, 42900)]
        [TestCase(ApiReturnCode.NotLoggedIn, 60000)]
        [TestCase(ApiReturnCode.AlreadyLoggedIn, 60001)]
        [TestCase(ApiReturnCode.PermissionDenied, 60002)]
        [TestCase(ApiReturnCode.InvalidCredentials, 60003)]
        [TestCase(ApiReturnCode.LoginFailedPendingVerification, 60004)]
        [TestCase(ApiReturnCode.LoginFailedUserBanned, 60005)]
        [TestCase(ApiReturnCode.InvalidInviteCode, 60100)]
        [TestCase(ApiReturnCode.PasswordIsEmpty, 60101)]
        [TestCase(ApiReturnCode.InvalidEmailAddress, 60102)]
        [TestCase(ApiReturnCode.UsernameAlreadyExists, 60103)]
        [TestCase(ApiReturnCode.EmailAlreadyExists, 60104)]
        public void BusinessCode_KeepsPublishedNumber(ApiReturnCode code, int expected)
        {
            Assert.That((int)code, Is.EqualTo(expected));
        }

        /// <summary>Checks that all backend members are represented and no two codes share a number.</summary>
        [Test]
        public void DeclaredCodes_AreCompleteAndUnique()
        {
            var codes = Enum.GetValues(typeof(ApiReturnCode)).Cast<ApiReturnCode>().ToArray();

            Assert.That(codes.Length, Is.EqualTo(23));
            Assert.That(codes.Distinct().Count(), Is.EqualTo(codes.Length));
        }

        /// <summary>Checks missing, legacy and unknown codes through the SDK's success and error readers.</summary>
        /// <returns>The test coroutine.</returns>
        [UnityTest]
        public IEnumerator Login_PreservesNumericAndMissingCodes()
        {
            return UniTask.ToCoroutine(async () =>
            {
                using var http = new StubHttpScope();
                var endpoint = new ApiEndpoint { Url = new Uri("https://api.invalid/api/") };
                var account = MajEnv.Online.GetContext(endpoint).Client.Account;
                var request = new LoginRequest("test", "credential");
                foreach (var code in new int?[] { 60001, 60004, 60005, 0, 11, 12, 69999, null })
                {
                    var number = code?.ToString(CultureInfo.InvariantCulture) ?? "null";
                    var body = "{\"code\":" + number + "}";
                    http.RespondWith(HttpStatusCode.OK, body);
                    var success = await account.LoginAsync(request);
                    Assert.That(success.IsSuccess, Is.True);
                    Assert.That((int?)success.Value!.Code, Is.EqualTo(code));
                    http.RespondWith(HttpStatusCode.Forbidden, body);
                    var failure = await account.LoginAsync(request);
                    Assert.That(failure.IsSuccess, Is.False);
                    Assert.That((int?)failure.Error!.Code, Is.EqualTo(code));
                }
                http.RespondWith(HttpStatusCode.Forbidden, "{}");
                Assert.That((await account.LoginAsync(request)).Error!.Code, Is.Null);
            });
        }
    }
}
