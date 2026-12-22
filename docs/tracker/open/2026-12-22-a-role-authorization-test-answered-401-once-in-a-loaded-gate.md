# A role authorization test answered 401 where it expected 403, once, in a push gate on a loaded machine

- **Found:** 2026-12-22
- **Who can move it:** an agent
- **Waits on:** nothing

`RoleAuthorizationTests.ATokenWithoutTheRole_IsRefused_With403_AndNoTokenAtAll_With401` failed once in the pre-push gate of the branch that added the JIT, 502, foreign key and connection pool commits (`Assert.Equal() Failure: Expected: Forbidden, Actual: Unauthorized`, line 50: a valid token without the route's role was answered as if it carried no valid token). 1,955 of 1,956 tests in that run passed. The machine was loaded: another repository's full test suite and a reviewing agent's migrator tests ran at the same time, and the gate took 54 minutes against about 10 on a quiet machine. Rerun alone with nothing else testing, the class passed 4 of 4, three times in a row. None of the branch's commits touches identity, tokens or the role filter.

The cause is unconfirmed. A 401 means the bearer handler did not validate the token; a signing key or clock read that misses its moment under load would fit, but nothing showed which.
